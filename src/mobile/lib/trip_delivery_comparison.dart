import 'package:material_ui/material_ui.dart';

import 'data/models.dart';
import 'order_detail_card.dart';
import 'order_product_line.dart';

class TripDeliveryComparison extends StatelessWidget {
  const TripDeliveryComparison({super.key, required this.order});
  final DriverOrder order;
  String mode(DeliveryLine line) => switch (line.mode) {
    'exchange' => 'Carga',
    'full_container' => 'Recipiente + Carga',
    'unit' => 'Venda por Unidade',
    _ => 'Somente Recipiente',
  };
  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final dark = colors.brightness == Brightness.dark;
    final results = {
      for (final result in order.outcomes) result.lineId: result,
    };
    final missing = order.lines
        .where(
          (line) =>
              results[line.id] != null &&
              results[line.id]!.delivered < line.quantity,
        )
        .toList();
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (order.containerReturns.isNotEmpty) ...[
          OrderDetailCard(
            title: 'Devoluções Anteriores Recolhidas',
            icon: Icons.inventory_2_outlined,
            children: [
              for (final item in order.containerReturns)
                Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Text(
                    '${item.quantity} × ${item.productName}',
                    style: const TextStyle(
                      fontWeight: FontWeight.w700,
                      height: 1.5,
                    ),
                  ),
                ),
              const Text(
                'Vazios de pendências anteriores adicionados à carga do entregador.',
                style: TextStyle(fontSize: 12, height: 1.6),
              ),
            ],
          ),
          const SizedBox(height: 14),
        ],
        OrderDetailCard(
          title: 'Previsto para a Viagem',
          icon: Icons.assignment_outlined,
          accent: colors.onSurfaceVariant,
          bodyPadding: const EdgeInsets.fromLTRB(14, 0, 14, 14),
          children: [
            for (final line in order.lines)
              Padding(
                padding: const EdgeInsets.only(top: 12),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    OrderProductLine(
                      quantity: line.quantity,
                      productName: line.name,
                      modeLabel: mode(line),
                    ),
                    if (line.mode == 'exchange')
                      Text(
                        'Vazios previstos para recolher: ${line.quantity - line.deferred}',
                        style: const TextStyle(fontSize: 12, height: 1.6),
                      ),
                  ],
                ),
              ),
          ],
        ),
        const SizedBox(height: 12),
        OrderDetailCard(
          title: 'Entregue de Fato',
          icon: Icons.check_circle_outline_rounded,
          background: Color.alphaBlend(
            colors.primary.withValues(alpha: 0.06),
            colors.surface,
          ),
          borderColor: colors.primary.withValues(alpha: 0.25),
          bodyPadding: const EdgeInsets.fromLTRB(14, 0, 14, 14),
          children: [
            if (order.dispatchStatus != 'delivered')
              const Padding(
                padding: EdgeInsets.only(top: 10),
                child: Text(
                  'As quantidades aparecerão após a confirmação desta viagem.',
                  style: TextStyle(height: 1.6),
                ),
              ),
            if (order.dispatchStatus == 'delivered')
              for (final line in order.lines)
                Padding(
                  padding: const EdgeInsets.only(top: 12),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      if (results[line.id] case final result?) ...[
                        OrderProductLine(
                          quantity: result.delivered,
                          productName: line.name,
                          modeLabel: mode(line),
                        ),
                        if (line.mode == 'exchange')
                          Text(
                            'Vazios recolhidos: ${result.collected}',
                            style: const TextStyle(fontSize: 12, height: 1.6),
                          ),
                        if (result.delivered < line.quantity)
                          Text(
                            result.delivered == 0
                                ? 'Não Entregue'
                                : 'Entrega Parcial',
                            style: TextStyle(
                              fontWeight: FontWeight.w600,
                              fontSize: 12,
                              height: 1.6,
                            ),
                          ),
                      ] else ...[
                        Text(
                          line.name,
                          style: const TextStyle(
                            fontWeight: FontWeight.w600,
                            height: 1.5,
                          ),
                        ),
                        Text(
                          mode(line),
                          style: const TextStyle(fontSize: 12, height: 1.6),
                        ),
                        const Text(
                          'Sem confirmação registrada para este produto.',
                          style: TextStyle(height: 1.6),
                        ),
                      ],
                    ],
                  ),
                ),
          ],
        ),
        if (order.dispatchStatus == 'delivered' && missing.isNotEmpty) ...[
          const SizedBox(height: 12),
          OrderDetailCard(
            title: 'Não Entregue Nesta Viagem',
            icon: Icons.warning_amber_rounded,
            background: dark
                ? const Color(0xFF3B2B0F)
                : const Color(0xFFFFFBF1),
            borderColor: dark
                ? const Color(0xFF756036)
                : const Color(0xFFEAD5A1),
            foreground: dark
                ? const Color(0xFFFFD78A)
                : const Color(0xFF805A10),
            accent: dark ? const Color(0xFFFFD78A) : const Color(0xFF805A10),
            bodyPadding: const EdgeInsets.fromLTRB(14, 0, 14, 14),
            children: [
              for (final line in missing)
                Padding(
                  padding: const EdgeInsets.only(top: 8),
                  child: OrderProductLine(
                    quantity: line.quantity - results[line.id]!.delivered,
                    productName: line.name,
                    modeLabel: mode(line),
                  ),
                ),
              const Padding(
                padding: EdgeInsets.only(top: 10),
                child: Text(
                  'Saldo desta viagem. Consulte o progresso do pedido para ver a pendência atual.',
                  style: TextStyle(fontSize: 12, height: 1.6),
                ),
              ),
            ],
          ),
        ],
      ],
    );
  }
}
