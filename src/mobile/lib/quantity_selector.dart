import 'package:material_ui/material_ui.dart';

class QuantitySelector extends StatelessWidget {
  const QuantitySelector({
    super.key,
    required this.label,
    required this.value,
    required this.max,
    required this.onChanged,
    this.min = 0,
    this.enabled = true,
  });
  final String label;
  final int value, min, max;
  final bool enabled;
  final ValueChanged<int> onChanged;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          label,
          style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
        ),
        const SizedBox(height: 8),
        Container(
          decoration: BoxDecoration(
            color: colors.surface,
            border: Border.all(color: colors.outlineVariant),
            borderRadius: BorderRadius.circular(12),
          ),
          child: Row(
            children: [
              IconButton(
                tooltip: 'Diminuir $label',
                onPressed: enabled && value > min
                    ? () => onChanged(value - 1)
                    : null,
                icon: const Icon(Icons.remove_rounded),
              ),
              Expanded(child: _QuantityCombo(selector: this)),
              IconButton(
                tooltip: 'Aumentar $label',
                onPressed: enabled && value < max
                    ? () => onChanged(value + 1)
                    : null,
                icon: const Icon(Icons.add_rounded),
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.only(top: 6),
          child: Text(
            'De $min a $max',
            style: TextStyle(fontSize: 12, color: colors.onSurfaceVariant),
          ),
        ),
      ],
    );
  }
}

class _QuantityCombo extends StatefulWidget {
  const _QuantityCombo({required this.selector});
  final QuantitySelector selector;
  @override
  State<_QuantityCombo> createState() => _QuantityComboState();
}

class _QuantityComboState extends State<_QuantityCombo> {
  final menu = MenuController();
  final focus = FocusNode();
  @override
  void dispose() {
    focus.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final selector = widget.selector;
    final colors = Theme.of(context).colorScheme;
    return RawMenuAnchor(
      controller: menu,
      childFocusNode: focus,
      consumeOutsideTaps: true,
      builder: (context, controller, child) => PopScope(
        canPop: !controller.isOpen,
        onPopInvokedWithResult: (didPop, result) {
          if (!didPop && controller.isOpen) controller.close();
        },
        child: Semantics(
          label: 'Selecionar ${selector.label}',
          expanded: controller.isOpen,
          child: TextButton(
            focusNode: focus,
            onPressed: selector.enabled && selector.max > selector.min
                ? () =>
                      controller.isOpen ? controller.close() : controller.open()
                : null,
            child: Row(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                Text(
                  '${selector.value}',
                  style: TextStyle(
                    fontSize: 20,
                    fontWeight: FontWeight.w700,
                    color: colors.onSurface,
                  ),
                ),
                const SizedBox(width: 8),
                const Icon(Icons.expand_more_rounded, size: 19),
              ],
            ),
          ),
        ),
      ),
      overlayBuilder: (context, info) {
        final height = ((selector.max - selector.min + 1) * 52.0).clamp(
          52.0,
          312.0,
        );
        final below = info.overlaySize.height - info.anchorRect.bottom - 8;
        final above = info.anchorRect.top - 8;
        final openBelow = below >= height || below >= above;
        final available = openBelow ? below : above;
        final menuHeight = height.clamp(
          0.0,
          available.clamp(0.0, double.infinity),
        );
        return Positioned(
          left: info.anchorRect.left,
          top: openBelow
              ? info.anchorRect.bottom + 4
              : info.anchorRect.top - menuHeight - 4,
          width: info.anchorRect.width,
          height: menuHeight,
          child: TapRegion(
            groupId: info.tapRegionGroupId,
            child: Material(
              elevation: 6,
              color: colors.surface,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: colors.outlineVariant),
              ),
              clipBehavior: Clip.antiAlias,
              child: _QuantityOptions(
                selector: selector,
                onSelected: (value) {
                  menu.close();
                  selector.onChanged(value);
                },
              ),
            ),
          ),
        );
      },
    );
  }
}

// Build long ranges lazily, rather than creating every permitted quantity at once.
class _QuantityOptions extends StatefulWidget {
  const _QuantityOptions({required this.selector, required this.onSelected});
  final QuantitySelector selector;
  final ValueChanged<int> onSelected;
  @override
  State<_QuantityOptions> createState() => _QuantityOptionsState();
}

class _QuantityOptionsState extends State<_QuantityOptions> {
  late final controller = ScrollController(
    initialScrollOffset: (widget.selector.value - widget.selector.min) * 52.0,
  );
  @override
  void dispose() {
    controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => ListView.builder(
    key: ValueKey('quantity-options-${widget.selector.label}'),
    controller: controller,
    padding: EdgeInsets.zero,
    itemExtent: 52,
    itemCount: widget.selector.max - widget.selector.min + 1,
    itemBuilder: (context, index) {
      final value = index + widget.selector.min;
      return ListTile(
        title: Text('$value'),
        selected: value == widget.selector.value,
        trailing: value == widget.selector.value
            ? const Icon(Icons.check_rounded)
            : null,
        onTap: () => widget.onSelected(value),
      );
    },
  );
}
