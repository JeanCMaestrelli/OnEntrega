import 'package:material_ui/material_ui.dart';

import 'phone_formatter.dart';
import 'data/models.dart';
import 'delivery_dialog.dart';
import 'delivery_route_page.dart';
import 'order_card.dart';
import 'order_detail_card.dart';
import 'order_product_line.dart';
import 'session.dart';
import 'trip_delivery_comparison.dart';

class OrderDetailsPage extends StatefulWidget {
  const OrderDetailsPage({
    super.key,
    required this.session,
    required this.orderId,
    required this.dispatchId,
  });
  final DriverSession session;
  final String orderId;
  final String? dispatchId;
  @override
  State<OrderDetailsPage> createState() => _OrderDetailsPageState();
}

class _OrderDetailsPageState extends State<OrderDetailsPage> {
  bool openingConfirmation = false;
  DriverSession get session => widget.session;

  Future<void> confirm(DriverOrder order) async {
    if (openingConfirmation || session.deliveryActionBlocker(order) != null) {
      return;
    }
    setState(() => openingConfirmation = true);
    final saved = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => DeliveryDialog(session: session, order: order),
    );
    if (!mounted) return;
    setState(() => openingConfirmation = false);
    if (saved == true) Navigator.of(context).pop();
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: session,
    builder: (context, _) {
      final order = session.visibleOperation?.orders
          .where(
            (o) => o.id == widget.orderId && o.dispatchId == widget.dispatchId,
          )
          .firstOrNull;
      final colors = Theme.of(context).colorScheme;
      final busy = session.busy || openingConfirmation;
      final completed = order?.dispatchStatus == 'delivered';
      final blocker = order == null || completed
          ? null
          : session.deliveryActionBlocker(order);
      final hasFailure = session.commands.any((c) => c.failure != null);
      final refreshLabel = hasFailure
          ? 'Sincronizar Registros'
          : 'Atualizar Carga';
      final error = session.error ?? session.syncError;
      void close() {
        if (!busy) Navigator.of(context).pop();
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
                    key: const Key('order-details-header'),
                    padding: const EdgeInsets.fromLTRB(20, 12, 12, 16),
                    decoration: BoxDecoration(
                      color: colors.surface,
                      border: Border(
                        bottom: BorderSide(color: colors.outlineVariant),
                      ),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Semantics(
                                header: true,
                                child: Text(
                                  order == null
                                      ? 'Detalhes do Pedido'
                                      : 'Pedido #${order.number.toString().padLeft(6, '0')}',
                                  style: TextStyle(
                                    color: colors.primary,
                                    fontWeight: FontWeight.w800,
                                    fontSize: 20,
                                    height: 1.25,
                                  ),
                                ),
                              ),
                            ),
                            if (order != null)
                              IconButton(
                                constraints: const BoxConstraints(
                                  minWidth: 48,
                                  minHeight: 48,
                                ),
                                tooltip: refreshLabel,
                                onPressed: busy || session.syncing
                                    ? null
                                    : () => session.refreshOperation(
                                        ordersPage:
                                            session
                                                .visibleOperation
                                                ?.ordersPage ??
                                            1,
                                      ),
                                icon: const Icon(Icons.refresh_rounded),
                              ),
                            IconButton(
                              constraints: const BoxConstraints(
                                minWidth: 48,
                                minHeight: 48,
                              ),
                              tooltip: 'Fechar janela',
                              onPressed: busy ? null : close,
                              icon: const Icon(Icons.close_rounded),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                  Expanded(
                    child: SingleChildScrollView(
                      key: const Key('order-details-scroll'),
                      padding: const EdgeInsets.all(16),
                      child: Center(
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 720),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              if (order == null)
                                const OrderDetailCard(
                                  icon: Icons.info_outline_rounded,
                                  title: 'Viagem Indisponível',
                                  children: [
                                    Text(
                                      'Esta viagem não está mais disponível na operação atual. Confira a lista de pedidos ou fale com a central.',
                                      style: TextStyle(height: 1.6),
                                    ),
                                  ],
                                )
                              else ...[
                                Wrap(
                                  spacing: 10,
                                  runSpacing: 8,
                                  crossAxisAlignment: WrapCrossAlignment.center,
                                  children: [
                                    _StatusChip(
                                      label: order.dispatchNumber == null
                                          ? 'Continuação da Entrega'
                                          : 'Viagem ${order.dispatchNumber}',
                                    ),
                                    _StatusChip(label: order.statusLabel),
                                    if (order.hasPendingCargo)
                                      const CargoPendingChip(),
                                    if (session.hasPending(order.dispatchId))
                                      const _StatusChip(
                                        label: 'Aguardando Sincronização',
                                        warning: true,
                                      ),
                                  ],
                                ),
                                const SizedBox(height: 16),
                                if (error != null) ...[
                                  _DetailMessage(message: error, error: true),
                                  const SizedBox(height: 16),
                                ],
                                if (blocker != null) ...[
                                  _DetailMessage(
                                    key: const Key('delivery-blocker'),
                                    message: blocker,
                                  ),
                                  const SizedBox(height: 16),
                                ],
                                OrderDetailCard(
                                  icon: Icons.person_outline_rounded,
                                  title: 'Cliente e Entrega',
                                  children: [
                                    Text(
                                      order.customer,
                                      style: TextStyle(
                                        fontSize: 18,
                                        fontWeight: FontWeight.w700,
                                        color: colors.onSurface,
                                        height: 1.4,
                                      ),
                                    ),
                                    const SizedBox(height: 8),
                                    Row(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      children: [
                                        Icon(
                                          Icons.phone_outlined,
                                          size: 18,
                                          color: colors.onSurfaceVariant,
                                        ),
                                        const SizedBox(width: 8),
                                        Expanded(
                                          child: Text(
                                            PhoneFormatter.format(order.phone),
                                            style: TextStyle(
                                              color: colors.onSurfaceVariant,
                                              fontSize: 15,
                                              height: 1.5,
                                            ),
                                          ),
                                        ),
                                      ],
                                    ),
                                    Padding(
                                      padding: const EdgeInsets.symmetric(
                                        vertical: 16,
                                      ),
                                      child: Divider(
                                        height: 1,
                                        color: colors.outlineVariant,
                                      ),
                                    ),
                                    Row(
                                      children: [
                                        Icon(
                                          Icons.location_on_outlined,
                                          size: 20,
                                          color: colors.primary,
                                        ),
                                        const SizedBox(width: 8),
                                        const Expanded(
                                          child: Text(
                                            'Endereço de Entrega',
                                            style: TextStyle(
                                              fontWeight: FontWeight.w700,
                                              fontSize: 14,
                                            ),
                                          ),
                                        ),
                                      ],
                                    ),
                                    const SizedBox(height: 10),
                                    SelectableText(
                                      order.address,
                                      style: TextStyle(
                                        color: colors.onSurface,
                                        fontSize: 15,
                                        height: 1.6,
                                      ),
                                    ),
                                    if (!completed && order.dispatchId != null)
                                      Padding(
                                        padding: const EdgeInsets.only(top: 12),
                                        child: OutlinedButton.icon(
                                          onPressed: busy
                                              ? null
                                              : () => showDeliveryRoute(
                                                  context,
                                                  session,
                                                  order.id,
                                                  order.dispatchId!,
                                                ),
                                          icon: const Icon(Icons.route_rounded),
                                          label: const Text('Ver Rota'),
                                        ),
                                      ),
                                  ],
                                ),
                                if (order.deliveryProgress != null) ...[
                                  const SizedBox(height: 16),
                                  DeliveryProgressPanel(
                                    progress: order.deliveryProgress!,
                                    prominentHeader: true,
                                  ),
                                ],
                                if (order.hasPendingCargo) ...[
                                  const SizedBox(height: 16),
                                  OrderDetailCard(
                                    icon: Icons.warning_amber_rounded,
                                    title: 'Pendência de Carga',
                                    children: [
                                      PendingCargoProducts(order: order),
                                      const SizedBox(height: 12),
                                      const Text(
                                        'Você pode iniciar a viagem. A confirmação da entrega será liberada após carregar os itens pendentes e atualizar a carga. As reservas das atribuições anteriores são respeitadas.',
                                        style: TextStyle(
                                          fontSize: 14,
                                          height: 1.6,
                                        ),
                                      ),
                                    ],
                                  ),
                                ],
                                const SizedBox(height: 24),
                                Semantics(
                                  header: true,
                                  child: Text(
                                    'Produtos da Viagem',
                                    style: TextStyle(
                                      color: colors.onSurface,
                                      fontSize: 17,
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                ),
                                const SizedBox(height: 12),
                                if (order.lines.isNotEmpty)
                                  TripDeliveryComparison(order: order)
                                else
                                  OrderDetailCard(
                                    icon: Icons.inventory_2_outlined,
                                    title: 'Itens Programados',
                                    children: [
                                      for (final item in order.items)
                                        Padding(
                                          padding: const EdgeInsets.only(
                                            bottom: 8,
                                          ),
                                          child: Text(
                                            item,
                                            style: const TextStyle(height: 1.6),
                                          ),
                                        ),
                                    ],
                                  ),
                                const SizedBox(height: 16),
                                OrderDetailCard(
                                  icon: Icons.payments_outlined,
                                  title: 'Pagamento',
                                  children: [
                                    Text(
                                      order.payment,
                                      style: const TextStyle(
                                        fontSize: 16,
                                        fontWeight: FontWeight.w600,
                                        height: 1.5,
                                      ),
                                    ),
                                    if (completed) ...[
                                      const SizedBox(height: 16),
                                      _AmountRow(
                                        label: 'Valor Entregue',
                                        cents: order.deliveredCents,
                                      ),
                                      const SizedBox(height: 8),
                                      _AmountRow(
                                        label: 'Recebido',
                                        cents: order.paidCents,
                                      ),
                                      const SizedBox(height: 8),
                                      _AmountRow(
                                        label: 'Pagamento Pendente',
                                        cents:
                                            order.deliveredCents -
                                            order.paidCents,
                                      ),
                                    ] else ...[
                                      const SizedBox(height: 8),
                                      Text(
                                        'O recebimento é registrado na confirmação da entrega.',
                                        style: TextStyle(
                                          color: colors.onSurfaceVariant,
                                          height: 1.6,
                                          fontSize: 14,
                                        ),
                                      ),
                                    ],
                                  ],
                                ),
                                if (order.notes?.trim().isNotEmpty == true) ...[
                                  const SizedBox(height: 16),
                                  OrderDetailCard(
                                    icon: Icons.notes_rounded,
                                    title: 'Observações',
                                    children: [
                                      Text(
                                        order.notes!,
                                        style: const TextStyle(
                                          fontSize: 15,
                                          height: 1.6,
                                        ),
                                      ),
                                    ],
                                  ),
                                ],
                              ],
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
                  Container(
                    key: const Key('order-details-footer'),
                    width: double.infinity,
                    padding: const EdgeInsets.all(16),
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
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            if (order != null) ...[
                              Semantics(
                                container: true,
                                label:
                                    'Total do Pedido: ${centsText((order.total * 100).round())}',
                                excludeSemantics: true,
                                child: Container(
                                  key: const Key('order-details-total'),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 16,
                                    vertical: 12,
                                  ),
                                  decoration: BoxDecoration(
                                    color: Color.alphaBlend(
                                      colors.primary.withValues(alpha: 0.08),
                                      colors.surface,
                                    ),
                                    border: Border.all(
                                      color: colors.primary.withValues(
                                        alpha: 0.16,
                                      ),
                                    ),
                                    borderRadius: BorderRadius.circular(12),
                                  ),
                                  child: Wrap(
                                    alignment: WrapAlignment.spaceBetween,
                                    crossAxisAlignment:
                                        WrapCrossAlignment.center,
                                    spacing: 16,
                                    runSpacing: 4,
                                    children: [
                                      Text(
                                        'Total do Pedido',
                                        style: TextStyle(
                                          color: colors.primary,
                                          fontSize: 14,
                                          height: 1.3,
                                          fontWeight: FontWeight.w700,
                                        ),
                                      ),
                                      Text(
                                        centsText((order.total * 100).round()),
                                        style: TextStyle(
                                          color: colors.primary,
                                          fontSize: 20,
                                          height: 1.2,
                                          fontWeight: FontWeight.w800,
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                              ),
                              const SizedBox(height: 12),
                            ],
                            OverflowBar(
                              alignment: MainAxisAlignment.end,
                              spacing: 12,
                              overflowSpacing: 8,
                              children: [
                                TextButton(
                                  style: TextButton.styleFrom(
                                    minimumSize: const Size(48, 48),
                                  ),
                                  onPressed: busy ? null : close,
                                  child: const Text('Cancelar'),
                                ),
                                if (order != null &&
                                    !completed &&
                                    order.dispatchId != null &&
                                    order.lines.isNotEmpty)
                                  FilledButton.icon(
                                    style: FilledButton.styleFrom(
                                      minimumSize: const Size(48, 48),
                                    ),
                                    onPressed: busy || blocker != null
                                        ? null
                                        : () => confirm(order),
                                    icon: Icon(
                                      order.dispatchStatus == 'assigned'
                                          ? Icons.play_arrow_rounded
                                          : Icons.task_alt_rounded,
                                      size: 20,
                                    ),
                                    label: Text(order.actionLabel),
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
    },
  );
}

class _StatusChip extends StatelessWidget {
  const _StatusChip({required this.label, this.warning = false});
  final String label;
  final bool warning;
  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final dark = colors.brightness == Brightness.dark;
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: warning
            ? (dark ? const Color(0xFF3B2B0F) : const Color(0xFFFFFBF1))
            : colors.secondaryContainer,
        borderRadius: BorderRadius.circular(8),
      ),
      child: Text(
        label,
        style: TextStyle(
          color: warning
              ? (dark ? const Color(0xFFFFD78A) : const Color(0xFF805A10))
              : colors.onSecondaryContainer,
          fontSize: 12,
          fontWeight: FontWeight.w700,
        ),
      ),
    );
  }
}

class _DetailMessage extends StatelessWidget {
  const _DetailMessage({super.key, required this.message, this.error = false});
  final String message;
  final bool error;
  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final dark = colors.brightness == Brightness.dark;
    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: error
            ? colors.errorContainer
            : (dark ? const Color(0xFF3B2B0F) : const Color(0xFFFFFBF1)),
        borderRadius: BorderRadius.circular(12),
      ),
      child: Text(
        message,
        style: TextStyle(
          color: error
              ? colors.onErrorContainer
              : (dark ? const Color(0xFFFFD78A) : const Color(0xFF805A10)),
          fontSize: 14,
          height: 1.5,
        ),
      ),
    );
  }
}

class _AmountRow extends StatelessWidget {
  const _AmountRow({required this.label, required this.cents});
  final String label;
  final int cents;
  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Wrap(
      alignment: WrapAlignment.spaceBetween,
      spacing: 12,
      runSpacing: 4,
      children: [
        Text(
          label,
          style: TextStyle(color: colors.onSurfaceVariant, fontSize: 14),
        ),
        Text(
          centsText(cents),
          style: TextStyle(
            color: colors.onSurface,
            fontSize: 15,
            fontWeight: FontWeight.w700,
          ),
        ),
      ],
    );
  }
}
