import 'package:material_ui/material_ui.dart';

import 'data/models.dart';
import 'delivery_dialog.dart';
import 'order_detail_card.dart';
import 'order_product_line.dart';

class DeliveryProgressPanel extends StatelessWidget {
  const DeliveryProgressPanel({
    super.key,
    required this.progress,
    this.showItems = true,
    this.prominentHeader = false,
  });
  final OrderDeliveryProgress progress;
  final bool showItems, prominentHeader;
  @override
  Widget build(BuildContext context) {
    final pending = progress.pending > 0;
    final color = pending ? const Color(0xFF805A10) : const Color(0xFF145343);
    final information = <Widget>[
      Text(
        '${progress.delivered} de ${progress.ordered} unidades entregues · ${progress.pending} pendentes',
        style: TextStyle(color: color, fontSize: 12, height: 1.5),
      ),
      if (showItems)
        for (final item in progress.pendingItems)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: OrderProductLine(
              quantity: item.quantity,
              productName: item.name,
              modeLabel: item.modeLabel,
              color: color,
            ),
          ),
    ];
    if (prominentHeader) {
      return OrderDetailCard(
        title: pending ? 'Pendência de Entrega' : 'Todos os Produtos Entregues',
        icon: pending
            ? Icons.warning_amber_rounded
            : Icons.check_circle_outline_rounded,
        background: pending ? const Color(0xFFFFFBF1) : const Color(0xFFF0F7F3),
        borderColor: pending
            ? const Color(0xFFEAD5A1)
            : const Color(0xFFD1E5D9),
        foreground: color,
        accent: color,
        children: information,
      );
    }
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: pending ? const Color(0xFFFFFBF1) : const Color(0xFFF0F7F3),
        border: Border.all(
          color: pending ? const Color(0xFFEAD5A1) : const Color(0xFFD1E5D9),
        ),
        borderRadius: BorderRadius.circular(10),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          OrderSectionTitle(
            title: pending
                ? 'Pendência de Entrega'
                : 'Todos os Produtos Entregues',
            icon: pending
                ? Icons.warning_amber_rounded
                : Icons.check_circle_outline_rounded,
            color: color,
          ),
          const SizedBox(height: 4),
          ...information,
        ],
      ),
    );
  }
}

class DriverOrderCard extends StatelessWidget {
  const DriverOrderCard({
    super.key,
    required this.order,
    required this.pendingSync,
    required this.onDetails,
    required this.onDeliver,
    this.blocker,
    this.onRoute,
  });
  final DriverOrder order;
  final bool pendingSync;
  final VoidCallback? onDetails, onDeliver, onRoute;
  final String? blocker;
  @override
  Widget build(BuildContext context) {
    final complete = order.dispatchStatus == 'delivered';
    final primary = Theme.of(context).colorScheme.primary;
    final title = '#${order.number.toString().padLeft(6, '0')}';
    return Container(
      decoration: BoxDecoration(
        color: Colors.white,
        border: Border.all(
          color: complete ? const Color(0xFFDEE7E2) : const Color(0xFFC5DCD0),
        ),
        borderRadius: BorderRadius.circular(14),
      ),
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            InkWell(
              onTap: onDetails,
              borderRadius: BorderRadius.circular(6),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Wrap(
                    spacing: 8,
                    runSpacing: 6,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      Text(
                        title,
                        style: TextStyle(
                          color: primary,
                          fontWeight: FontWeight.w800,
                          fontSize: 16,
                        ),
                      ),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 4,
                        ),
                        decoration: BoxDecoration(
                          color: complete
                              ? const Color(0xFFF1F4F2)
                              : const Color(0xFFE8F3EC),
                          borderRadius: BorderRadius.circular(6),
                        ),
                        child: Text(
                          order.statusLabel,
                          style: TextStyle(
                            color: complete ? const Color(0xFF637873) : primary,
                            fontWeight: FontWeight.w600,
                            fontSize: 11,
                          ),
                        ),
                      ),
                      if (order.hasPendingCargo) const CargoPendingChip(),
                    ],
                  ),
                  const SizedBox(height: 10),
                  Text(
                    order.customer,
                    style: const TextStyle(
                      fontSize: 15,
                      fontWeight: FontWeight.w700,
                      height: 1.4,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    '${order.dispatchNumber == null ? 'Próxima Viagem' : 'Viagem ${order.dispatchNumber}'}${order.isContinuation ? ' · Continuação da Entrega' : ''}',
                    style: const TextStyle(
                      color: Color(0xFF637873),
                      fontSize: 12,
                      height: 1.5,
                    ),
                  ),
                ],
              ),
            ),
            if (pendingSync) ...[
              const SizedBox(height: 10),
              const Text(
                'Aguardando Sincronização',
                style: TextStyle(
                  color: Color(0xFF805A10),
                  fontSize: 12,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ],
            if (order.deliveryProgress != null) ...[
              const SizedBox(height: 14),
              DeliveryProgressPanel(
                progress: order.deliveryProgress!,
                showItems: !complete,
              ),
            ],
            if (!complete) ...[
              if (order.hasPendingCargo) ...[
                const SizedBox(height: 14),
                Container(
                  key: const Key('order-cargo-pending'),
                  width: double.infinity,
                  padding: const EdgeInsets.all(12),
                  decoration: BoxDecoration(
                    color: const Color(0xFFFFFBF1),
                    border: Border.all(color: const Color(0xFFEAD5A1)),
                    borderRadius: BorderRadius.circular(10),
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const OrderSectionTitle(
                        title: 'Pendência de Carga',
                        icon: Icons.warning_amber_rounded,
                        color: Color(0xFF805A10),
                      ),
                      PendingCargoProducts(
                        order: order,
                        color: const Color(0xFF805A10),
                      ),
                    ],
                  ),
                ),
              ],
              const SizedBox(height: 14),
              const OrderSectionTitle(
                title: 'Nesta Viagem',
                icon: Icons.assignment_outlined,
              ),
              for (final item in order.lines)
                Padding(
                  padding: const EdgeInsets.only(top: 5),
                  child: OrderProductLine(
                    quantity: item.quantity,
                    productName: item.name,
                    modeLabel: item.modeLabel,
                  ),
                ),
            ],
            const SizedBox(height: 14),
            Text(
              'Total do pedido: ${centsText((order.total * 100).round())}',
              style: const TextStyle(color: Color(0xFF637873), fontSize: 12),
            ),
            if (!complete &&
                order.dispatchId != null &&
                order.lines.isNotEmpty) ...[
              const SizedBox(height: 14),
              FilledButton.icon(
                onPressed:
                    order.dispatchStatus == 'in_delivery' &&
                        order.hasPendingCargo
                    ? null
                    : onDeliver,
                icon: Icon(
                  order.dispatchStatus == 'assigned'
                      ? Icons.play_arrow_rounded
                      : Icons.task_alt_rounded,
                  size: 20,
                ),
                label: Text(order.actionLabel),
              ),
              if (blocker != null)
                Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Text(
                    blocker!,
                    style: const TextStyle(
                      color: Color(0xFF805A10),
                      fontSize: 12,
                      height: 1.5,
                    ),
                  ),
                ),
            ],
            if (!complete && onRoute != null) ...[
              const SizedBox(height: 12),
              OutlinedButton.icon(
                onPressed: onRoute,
                icon: const Icon(Icons.route_rounded, size: 18),
                label: const Text('Ver Rota'),
              ),
            ],
            const SizedBox(height: 12),
            TextButton.icon(
              onPressed: onDetails,
              icon: const Icon(Icons.receipt_long_outlined, size: 18),
              label: const Text('Ver Detalhes'),
            ),
          ],
        ),
      ),
    );
  }
}

class CargoPendingChip extends StatelessWidget {
  const CargoPendingChip({super.key});
  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
    decoration: BoxDecoration(
      color: const Color(0xFFFFF1D2),
      borderRadius: BorderRadius.circular(6),
    ),
    child: const Tooltip(
      message: 'Pendência de Carga',
      child: Text(
        'Pend. de Carga',
        style: TextStyle(
          color: Color(0xFF805A10),
          fontWeight: FontWeight.w600,
          fontSize: 11,
        ),
      ),
    ),
  );
}
