import 'package:material_ui/material_ui.dart';

String vehicleTypeLabel(String type) => switch (type) {
  'motorcycle' => 'Moto',
  'pickup' => 'Caminhonete',
  _ => 'Outro',
};

class VehicleIcon extends StatelessWidget {
  const VehicleIcon({
    super.key,
    required this.type,
    this.size = 22,
    this.color,
  });
  final String type;
  final double size;
  final Color? color;

  @override
  Widget build(BuildContext context) {
    final foreground = color ?? IconTheme.of(context).color ?? Colors.black;
    return Semantics(
      label: vehicleTypeLabel(type),
      child: ExcludeSemantics(
        child: type == 'pickup'
            ? CustomPaint(
                size: Size.square(size),
                painter: _PickupPainter(foreground),
              )
            : Icon(
                type == 'motorcycle'
                    ? Icons.two_wheeler_outlined
                    : Icons.directions_car_outlined,
                size: size,
                color: foreground,
              ),
      ),
    );
  }
}

// Same pickup outline and coordinate grid as the central's vehicle icon.
class _PickupPainter extends CustomPainter {
  const _PickupPainter(this.color);
  final Color color;
  @override
  void paint(Canvas canvas, Size size) {
    canvas.save();
    canvas.scale(size.width / 24, size.height / 24);
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2
      ..strokeCap = StrokeCap.round
      ..strokeJoin = StrokeJoin.round;
    final body = Path()
      ..moveTo(4, 17)
      ..lineTo(2, 17)
      ..lineTo(2, 11)
      ..lineTo(12, 11)
      ..lineTo(12, 7)
      ..lineTo(17, 7)
      ..lineTo(22, 12)
      ..lineTo(22, 17)
      ..lineTo(20, 17)
      ..moveTo(8, 17)
      ..lineTo(16, 17)
      ..moveTo(12, 11)
      ..lineTo(12, 17)
      ..moveTo(15, 7)
      ..lineTo(15, 12)
      ..lineTo(22, 12);
    canvas.drawPath(body, paint);
    canvas.drawCircle(const Offset(6, 17), 2, paint);
    canvas.drawCircle(const Offset(18, 17), 2, paint);
    canvas.restore();
  }

  @override
  bool shouldRepaint(_PickupPainter oldDelegate) => oldDelegate.color != color;
}
