import 'package:material_ui/material_ui.dart';

class OrderSectionTitle extends StatelessWidget {
  const OrderSectionTitle({
    super.key,
    required this.title,
    required this.icon,
    this.color,
  });
  final String title;
  final IconData icon;
  final Color? color;
  @override
  Widget build(BuildContext context) => Row(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Icon(
        icon,
        size: 17,
        color: color ?? Theme.of(context).colorScheme.primary,
      ),
      const SizedBox(width: 7),
      Expanded(
        child: Semantics(
          header: true,
          child: Text(
            title,
            style: TextStyle(
              color: color,
              fontSize: 13,
              fontWeight: FontWeight.w700,
              height: 1.4,
            ),
          ),
        ),
      ),
    ],
  );
}

class OrderDetailCard extends StatelessWidget {
  const OrderDetailCard({
    super.key,
    required this.icon,
    required this.title,
    required this.children,
    this.background,
    this.borderColor,
    this.foreground,
    this.accent,
    this.bodyPadding = const EdgeInsets.all(16),
    this.headerActions = const [],
  });

  final IconData icon;
  final String title;
  final List<Widget> children;
  final Color? background, borderColor, foreground, accent;
  final EdgeInsetsGeometry bodyPadding;
  final List<Widget> headerActions;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final surface = background ?? colors.surface;
    final border = borderColor ?? colors.outlineVariant;
    final heading = accent ?? colors.primary;
    return Container(
      width: double.infinity,
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        color: surface,
        borderRadius: BorderRadius.circular(16),
      ),
      foregroundDecoration: BoxDecoration(
        border: Border.all(color: border),
        borderRadius: BorderRadius.circular(16),
      ),
      child: DefaultTextStyle.merge(
        style: TextStyle(color: foreground ?? colors.onSurface),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 13),
              decoration: BoxDecoration(
                color: Color.alphaBlend(
                  heading.withValues(alpha: 0.08),
                  surface,
                ),
                border: Border(bottom: BorderSide(color: border)),
              ),
              child: Row(
                children: [
                  Icon(icon, size: 20, color: heading),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Semantics(
                      header: true,
                      child: Text(
                        title,
                        style: TextStyle(
                          color: heading,
                          fontSize: 15,
                          fontWeight: FontWeight.w700,
                          height: 1.3,
                        ),
                      ),
                    ),
                  ),
                  ...headerActions,
                ],
              ),
            ),
            Padding(
              padding: bodyPadding,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: children,
              ),
            ),
          ],
        ),
      ),
    );
  }
}
