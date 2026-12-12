import 'package:material_ui/material_ui.dart';

import 'data/models.dart';

class OrderProductLine extends StatelessWidget {
  const OrderProductLine({
    super.key,
    required this.quantity,
    required this.productName,
    required this.modeLabel,
    this.color,
    this.fontSize = 13,
  });
  final int quantity;
  final String productName, modeLabel;
  final Color? color;
  final double fontSize;

  @override
  Widget build(BuildContext context) => Text.rich(
    TextSpan(
      children: [
        TextSpan(
          text: '$quantity × $productName',
          style: const TextStyle(fontWeight: FontWeight.w700),
        ),
        TextSpan(text: ' - $modeLabel'),
      ],
    ),
    style: TextStyle(
      color: color,
      fontSize: fontSize,
      height: 1.5,
      fontWeight: FontWeight.w400,
    ),
  );
}

class PendingCargoProducts extends StatelessWidget {
  const PendingCargoProducts({super.key, required this.order, this.color});
  final DriverOrder order;
  final Color? color;

  String fullModes(OrderCargoPending item) {
    final modes = order.lines
        .where(
          (line) =>
              (item.productId != null
                  ? line.productId == item.productId
                  : line.name == item.productName) &&
              line.mode != 'empty_container',
        )
        .map((line) => line.modeLabel)
        .toSet();
    return modes.isEmpty ? 'Recipiente Cheio' : modes.join(' / ');
  }

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      for (final item in order.pendingCargo) ...[
        if (item.full > 0)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: OrderProductLine(
              quantity: item.full,
              productName: item.productName,
              modeLabel: fullModes(item),
              color: color,
            ),
          ),
        if (item.empty > 0)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: OrderProductLine(
              quantity: item.empty,
              productName: item.productName,
              modeLabel: 'Somente Recipiente',
              color: color,
            ),
          ),
      ],
    ],
  );
}
