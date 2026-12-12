import 'package:material_ui/material_ui.dart';

import 'data/models.dart';
import 'order_detail_card.dart';
import 'quantity_selector.dart';
import 'session.dart';

String centsText(int cents, {bool currency = true}) =>
    '${currency ? 'R\$ ' : ''}${(cents ~/ 100).toString().replaceAllMapped(RegExp(r'\B(?=(\d{3})+(?!\d))'), (_) => '.')},${(cents % 100).toString().padLeft(2, '0')}';
int? parseCents(String text) {
  final value = text.trim();
  if (!RegExp(r'^(?:\d+|\d{1,3}(?:\.\d{3})+)(?:,\d{1,2})?$').hasMatch(value)) {
    return null;
  }
  final parts = value.replaceAll('.', '').split(',');
  final whole = int.tryParse(parts.first);
  if (whole == null || whole > 9999999999) return null;
  return whole * 100 +
      (parts.length == 1 ? 0 : int.parse(parts[1].padRight(2, '0')));
}

class DeliveryDialog extends StatefulWidget {
  const DeliveryDialog({super.key, required this.session, required this.order});
  final DriverSession session;
  final DriverOrder order;
  @override
  State<DeliveryDialog> createState() => _DeliveryDialogState();
}

class _DeliveryDialogState extends State<DeliveryDialog> {
  final form = GlobalKey<FormState>();
  final quantities = <String, int>{}, collected = <String, int>{};
  final received = TextEditingController();
  late final Map<String, ({int full, int empty})> capacity;
  bool saving = false, paidEdited = false;
  String? error;
  late String method;
  DriverOrder get order => widget.order;
  bool get completing => order.dispatchStatus == 'in_delivery';
  int get total => order.lines.fold(
    0,
    (sum, line) => sum + quantities[line.id]! * line.unitCents,
  );
  int get remaining => order.lines.fold(
    0,
    (sum, line) => sum + line.quantity - quantities[line.id]!,
  );
  DeliveryLine collectionLine(String product) => order.lines.firstWhere(
    (line) => line.productId == product && line.mode == 'exchange',
    orElse: () => order.lines.firstWhere((line) => line.productId == product),
  );
  int currentContainers(String product) {
    final line = collectionLine(product);
    return line.mode == 'exchange' ? quantities[line.id]! : 0;
  }

  int oldBalance(String product) => order.containerReturnBalances[product] ?? 0;
  int minCollected(String product) {
    final line = collectionLine(product);
    return (currentContainers(product) - order.deferredLimit(line)).clamp(
      0,
      currentContainers(product),
    );
  }

  int maxCollected(String product) =>
      (currentContainers(product) + oldBalance(product)).clamp(0, 2147483647);
  int maxDelivered(DeliveryLine line) {
    final available = capacity[line.productId] ?? (full: 0, empty: 0);
    final other = order.lines
        .where(
          (i) =>
              i.id != line.id &&
              i.productId == line.productId &&
              (i.mode == 'empty_container') == (line.mode == 'empty_container'),
        )
        .fold<int>(0, (sum, i) => sum + (quantities[i.id] ?? 0));
    return ((line.mode == 'empty_container'
                ? available.empty
                : available.full) -
            other)
        .clamp(0, line.quantity);
  }

  void changeQuantity(DeliveryLine line, int quantity) {
    setState(() {
      quantities[line.id] = quantity;
      collected[line.productId] = collected[line.productId]!.clamp(
        minCollected(line.productId),
        maxCollected(line.productId),
      );
      if (!paidEdited) {
        received.text = centsText(
          order.payment.startsWith('Pagamento posterior') ||
                  method == 'unspecified'
              ? 0
              : total,
          currency: false,
        );
      }
      error = null;
    });
  }

  @override
  void initState() {
    super.initState();
    capacity = widget.session.deliveryCapacity(order);
    for (final line in order.lines) {
      quantities[line.id] = maxDelivered(line);
      collected.putIfAbsent(line.productId, () => 0);
    }
    for (final product in collected.keys) {
      final line = collectionLine(product);
      collected[product] = (currentContainers(product) - line.deferred).clamp(
        minCollected(product),
        currentContainers(product),
      );
    }
    method = order.payment.endsWith('Pix')
        ? 'pix'
        : order.payment.endsWith('Cartão')
        ? 'card'
        : order.payment.endsWith('Dinheiro')
        ? 'cash'
        : '';
    received.text = centsText(
      order.payment.startsWith('Pagamento posterior') ? 0 : total,
      currency: false,
    );
    if (parseCents(received.text) == 0) method = 'unspecified';
  }

  @override
  void dispose() {
    received.dispose();
    super.dispose();
  }

  Future<void> save() async {
    if (saving || !form.currentState!.validate()) return;
    final blocker = widget.session.deliveryActionBlocker(order);
    if (blocker != null) {
      setState(() => error = blocker);
      return;
    }
    if (completing && total <= 0) {
      setState(() => error = 'Selecione ao menos uma unidade entregue.');
      return;
    }
    setState(() {
      saving = true;
      error = null;
    });
    final success = await widget.session.recordDelivery(
      order,
      items: completing
          ? order.lines
                .map(
                  (line) => <String, dynamic>{
                    'orderItemId': line.id,
                    'deliveredQuantity': quantities[line.id],
                    'collectedQuantity': line.mode == 'exchange'
                        ? collected[line.productId]!.clamp(
                            0,
                            quantities[line.id]!,
                          )
                        : 0,
                  },
                )
                .toList()
          : null,
      containerReturns: completing
          ? [
              for (final product in collected.keys)
                if (collected[product]! > currentContainers(product))
                  <String, dynamic>{
                    'productId': product,
                    'quantity':
                        collected[product]! - currentContainers(product),
                  },
            ]
          : const [],
      paidCents: completing ? parseCents(received.text)! : 0,
      paymentMethod: completing && parseCents(received.text) == 0
          ? 'unspecified'
          : method,
    );
    if (!mounted) return;
    if (success) {
      Navigator.of(context).pop(true);
    } else {
      setState(() {
        saving = false;
        error =
            widget.session.error ??
            'Não foi possível registrar. Confira os dados da viagem.';
      });
    }
  }

  Widget productCard(DeliveryLine line) {
    final product = line.productId,
        q = quantities[line.id]!,
        c = collected[product]!;
    final current = currentContainers(product),
        previous = (c - current).clamp(0, c);
    final showCollected =
        line.mode != 'unit' &&
        collectionLine(product).id == line.id &&
        (line.mode == 'exchange' || oldBalance(product) > 0);
    return OrderDetailCard(
      title: line.name,
      icon: Icons.inventory_2_outlined,
      children: [
        Text(
          'Previsto nesta viagem: ${line.quantity} · ${centsText(line.unitCents)} por unidade',
          style: const TextStyle(fontSize: 12, height: 1.6),
        ),
        const SizedBox(height: 16),
        QuantitySelector(
          key: ValueKey('delivered-${line.id}'),
          label: 'Quantidade Entregue',
          value: q,
          max: maxDelivered(line),
          enabled: !saving,
          onChanged: (value) => changeQuantity(line, value),
        ),
        Padding(
          padding: const EdgeInsets.only(top: 8),
          child: Text(
            'Disponível para esta viagem: até ${maxDelivered(line)} ${line.mode == 'unit'
                ? 'unidades'
                : line.mode == 'empty_container'
                ? 'vazios'
                : 'cheios'}.',
            style: const TextStyle(fontSize: 12, height: 1.5),
          ),
        ),
        if (showCollected) ...[
          const Divider(height: 32),
          QuantitySelector(
            key: ValueKey('collected-${line.id}'),
            label: 'Vazios Recolhidos',
            value: c,
            min: minCollected(product),
            max: maxCollected(product),
            enabled: !saving,
            onChanged: (value) => setState(() => collected[product] = value),
          ),
          const SizedBox(height: 10),
          Text(
            'Desta entrega: $current. Pendentes de devoluções anteriores: ${oldBalance(product)}.',
            style: const TextStyle(fontSize: 12, height: 1.6),
          ),
          const SizedBox(height: 6),
          Text(
            'Selecionado: ${c - previous} desta entrega e $previous de devoluções anteriores.',
            style: const TextStyle(
              fontSize: 12,
              height: 1.6,
              fontWeight: FontWeight.w600,
            ),
          ),
          const SizedBox(height: 6),
          Text(
            line.mode != 'exchange'
                ? 'Esta modalidade não exige recolher recipientes da entrega atual.'
                : current == 0
                ? 'Selecione a quantidade entregue para calcular a devolução desta viagem.'
                : minCollected(product) < current
                ? '${(current - c).clamp(0, current)} desta entrega ficarão para devolver depois. A pendência será registrada no histórico do cliente.'
                : 'Este pedido exige recolher os $current recipientes da entrega atual.',
            style: const TextStyle(fontSize: 12, height: 1.6),
          ),
        ],
      ],
    );
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: widget.session,
    builder: (context, _) => buildDialog(context),
  );

  Widget buildDialog(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final blocker = widget.session.deliveryActionBlocker(order);
    final message = blocker ?? error;
    void close() {
      if (!saving) Navigator.of(context).pop(false);
    }

    return PopScope(
      canPop: false,
      child: Dialog.fullscreen(
        child: Scaffold(
          backgroundColor: colors.surfaceContainerLow,
          body: SafeArea(
            child: Column(
              children: [
                Container(
                  key: const Key('delivery-header'),
                  padding: const EdgeInsets.fromLTRB(20, 12, 12, 16),
                  decoration: BoxDecoration(
                    color: colors.surface,
                    border: Border(
                      bottom: BorderSide(color: colors.outlineVariant),
                    ),
                  ),
                  child: Row(
                    children: [
                      Expanded(
                        child: Semantics(
                          header: true,
                          child: Text(
                            completing
                                ? 'Confirmar Entrega'
                                : order.actionLabel,
                            style: TextStyle(
                              color: colors.primary,
                              fontWeight: FontWeight.w800,
                              fontSize: 20,
                              height: 1.25,
                            ),
                          ),
                        ),
                      ),
                      IconButton(
                        tooltip: 'Fechar janela',
                        onPressed: saving ? null : close,
                        icon: const Icon(Icons.close_rounded),
                      ),
                    ],
                  ),
                ),
                Expanded(
                  child: SingleChildScrollView(
                    key: const Key('delivery-scroll'),
                    padding: const EdgeInsets.all(16),
                    child: Center(
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 720),
                        child: Form(
                          key: form,
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Wrap(
                                spacing: 10,
                                runSpacing: 8,
                                children: [
                                  Chip(
                                    label: Text(
                                      'Pedido #${order.number.toString().padLeft(6, '0')}',
                                    ),
                                  ),
                                  Chip(
                                    label: Text(
                                      order.dispatchNumber == null
                                          ? 'Continuação'
                                          : 'Viagem ${order.dispatchNumber}',
                                    ),
                                  ),
                                ],
                              ),
                              const SizedBox(height: 16),
                              OrderDetailCard(
                                title: 'Cliente e Registro',
                                icon: Icons.person_outline_rounded,
                                children: [
                                  Text(
                                    order.customer,
                                    style: const TextStyle(
                                      fontSize: 16,
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                  const SizedBox(height: 8),
                                  const Text(
                                    'O registro fica salvo neste aparelho e é sincronizado com a central quando houver conexão.',
                                    style: TextStyle(fontSize: 12, height: 1.6),
                                  ),
                                ],
                              ),
                              if (message != null) ...[
                                const SizedBox(height: 16),
                                OrderDetailCard(
                                  title: 'Confira os Dados',
                                  icon: Icons.info_outline_rounded,
                                  accent: colors.error,
                                  children: [
                                    Text(
                                      message,
                                      style: const TextStyle(height: 1.6),
                                    ),
                                  ],
                                ),
                              ],
                              if (completing) ...[
                                for (final line in order.lines) ...[
                                  const SizedBox(height: 16),
                                  productCard(line),
                                ],
                                if (remaining > 0) ...[
                                  const SizedBox(height: 16),
                                  OrderDetailCard(
                                    title: 'Entrega Parcial',
                                    icon: Icons.local_shipping_outlined,
                                    children: [
                                      Text(
                                        '$remaining ${remaining == 1 ? 'unidade continuará pendente' : 'unidades continuarão pendentes'} para outra viagem. O pedido permanece Em Entrega até entregar todos os itens.',
                                        style: const TextStyle(height: 1.6),
                                      ),
                                    ],
                                  ),
                                ],
                                const SizedBox(height: 16),
                                OrderDetailCard(
                                  title: 'Recebimento',
                                  icon: Icons.payments_outlined,
                                  children: [
                                    Text(
                                      'Valor dos itens entregues: ${centsText(total)}',
                                      style: const TextStyle(
                                        fontWeight: FontWeight.w700,
                                        height: 1.5,
                                      ),
                                    ),
                                    const SizedBox(height: 18),
                                    Focus(
                                      onFocusChange: (focused) {
                                        final cents = parseCents(received.text);
                                        if (!focused && cents != null) {
                                          received.text = centsText(
                                            cents,
                                            currency: false,
                                          );
                                        }
                                      },
                                      child: TextFormField(
                                        key: const Key('delivery-paid'),
                                        controller: received,
                                        enabled: !saving,
                                        keyboardType:
                                            const TextInputType.numberWithOptions(
                                              decimal: true,
                                            ),
                                        decoration: const InputDecoration(
                                          labelText: 'Valor recebido (R\$)',
                                          hintText: '0,00',
                                          errorMaxLines: 4,
                                        ),
                                        onChanged: (_) => paidEdited = true,
                                        validator: (text) {
                                          final value = parseCents(text ?? '');
                                          if (value == null) {
                                            return 'Use o padrão 120,00, com até duas casas decimais.';
                                          }
                                          if (value > total) {
                                            return 'O valor excede os itens entregues.';
                                          }
                                          if (value < total &&
                                              !order.allowPayLater) {
                                            return 'O cliente não tem autorização para pagar depois.';
                                          }
                                          return null;
                                        },
                                      ),
                                    ),
                                    const SizedBox(height: 18),
                                    DropdownButtonFormField<String>(
                                      isExpanded: true,
                                      initialValue: method.isEmpty
                                          ? null
                                          : method,
                                      hint: const Text(
                                        'Selecione como recebeu',
                                      ),
                                      decoration: const InputDecoration(
                                        labelText: 'Forma do Recebimento',
                                        errorMaxLines: 4,
                                      ),
                                      items: const [
                                        DropdownMenuItem(
                                          value: 'unspecified',
                                          child: Text('Não recebido'),
                                        ),
                                        DropdownMenuItem(
                                          value: 'cash',
                                          child: Text('Dinheiro'),
                                        ),
                                        DropdownMenuItem(
                                          value: 'card',
                                          child: Text('Cartão'),
                                        ),
                                        DropdownMenuItem(
                                          value: 'pix',
                                          child: Text('Pix'),
                                        ),
                                      ],
                                      onChanged: saving
                                          ? null
                                          : (value) => setState(() {
                                              method = value!;
                                              if (method == 'unspecified') {
                                                received.text = centsText(
                                                  0,
                                                  currency: false,
                                                );
                                                paidEdited = true;
                                              }
                                            }),
                                      validator: (value) =>
                                          (parseCents(received.text) ?? 0) >
                                                  0 &&
                                              ![
                                                'cash',
                                                'card',
                                                'pix',
                                              ].contains(value)
                                          ? 'Informe como recebeu o pagamento.'
                                          : null,
                                    ),
                                    const SizedBox(height: 12),
                                    Text(
                                      order.allowPayLater
                                          ? 'O saldo não recebido ficará pendente para este cliente.'
                                          : 'Este cliente precisa pagar integralmente o valor entregue.',
                                      style: const TextStyle(
                                        fontSize: 12,
                                        height: 1.6,
                                      ),
                                    ),
                                  ],
                                ),
                              ] else ...[
                                const SizedBox(height: 16),
                                const OrderDetailCard(
                                  title: 'Próxima Etapa',
                                  icon: Icons.local_shipping_outlined,
                                  children: [
                                    Text(
                                      'Você pode iniciar com carga parcial. Para confirmar a entrega, reponha os itens pendentes e atualize a carga. Depois, selecione somente o que entregou; o restante continuará pendente para outra viagem.',
                                      style: TextStyle(height: 1.6),
                                    ),
                                  ],
                                ),
                              ],
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
                Container(
                  key: const Key('delivery-footer'),
                  padding: const EdgeInsets.fromLTRB(16, 12, 16, 16),
                  decoration: BoxDecoration(
                    color: colors.surface,
                    border: Border(
                      top: BorderSide(color: colors.outlineVariant),
                    ),
                  ),
                  child: Center(
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 720),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          if (completing) ...[
                            Container(
                              padding: const EdgeInsets.all(14),
                              decoration: BoxDecoration(
                                color: colors.primary.withValues(alpha: .06),
                                borderRadius: BorderRadius.circular(12),
                                border: Border.all(
                                  color: colors.outlineVariant,
                                ),
                              ),
                              child: Row(
                                children: [
                                  const Expanded(
                                    child: Text(
                                      'Valor Entregue',
                                      style: TextStyle(
                                        fontWeight: FontWeight.w600,
                                      ),
                                    ),
                                  ),
                                  Text(
                                    centsText(total),
                                    style: TextStyle(
                                      fontSize: 19,
                                      fontWeight: FontWeight.w800,
                                      color: colors.primary,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            const SizedBox(height: 12),
                          ],
                          Row(
                            children: [
                              TextButton(
                                onPressed: saving ? null : close,
                                child: const Text('Cancelar'),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: FilledButton(
                                  onPressed: saving || blocker != null
                                      ? null
                                      : save,
                                  child: Text(
                                    saving
                                        ? 'Salvando…'
                                        : completing
                                        ? 'Registrar Entrega'
                                        : order.actionLabel,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
