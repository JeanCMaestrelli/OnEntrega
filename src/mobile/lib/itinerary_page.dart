import 'package:material_ui/material_ui.dart';

import 'delivery_map_canvas.dart';
import 'delivery_route_page.dart';
import 'data/route_models.dart';
import 'itinerary_controller.dart';
import 'session.dart';

Future<void> showItinerary(BuildContext context, DriverSession session) =>
    showDialog<void>(
      context: context,
      useSafeArea: false,
      barrierDismissible: false,
      builder: (_) => ItineraryPage(session: session),
    );

class ItineraryPage extends StatefulWidget {
  const ItineraryPage({
    super.key,
    required this.session,
    this.mapBuilder,
    this.deliveryMapBuilder,
    this.launchNavigation,
  });
  final DriverSession session;
  final Widget Function(BuildContext context, ItineraryController controller)?
  mapBuilder;
  final DeliveryMapBuilder? deliveryMapBuilder;
  final Future<bool> Function(Uri url)? launchNavigation;
  @override
  State<ItineraryPage> createState() => _ItineraryPageState();
}

class _ItineraryPageState extends State<ItineraryPage>
    with WidgetsBindingObserver {
  late final ItineraryController controller;
  String? routeError;
  bool openingRoute = false;
  @override
  void initState() {
    super.initState();
    controller = ItineraryController(widget.session);
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) => controller
      .setForeground(state == AppLifecycleState.resumed && !openingRoute);
  bool get canOpenRoute =>
      controller.available &&
      !controller.saving &&
      !controller.dirty &&
      !controller.changedElsewhere &&
      !openingRoute &&
      !widget.session.busy;

  Future<void> openStop(ItineraryStop stop) async {
    if (!canOpenRoute) return;
    setState(() {
      openingRoute = true;
      routeError = null;
    });
    controller.setForeground(false);
    try {
      final ready = await widget.session.prepareDeliveryRoute(
        stop.orderId,
        stop.dispatchId,
      );
      if (!mounted || !controller.available) return;
      if (!ready) {
        setState(
          () => routeError =
              widget.session.error ??
              'Não foi possível abrir esta entrega. Atualize as paradas.',
        );
        return;
      }
      await showDeliveryRoute(
        context,
        widget.session,
        stop.orderId,
        stop.dispatchId,
        mapBuilder: widget.deliveryMapBuilder,
        launchNavigation: widget.launchNavigation,
      );
    } finally {
      if (mounted) {
        setState(() => openingRoute = false);
        controller.setForeground(true);
      }
    }
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: controller,
    builder: (context, _) {
      final colors = Theme.of(context).colorScheme, next = controller.next;
      final located = controller.stops
          .where((s) => s.destination != null)
          .toList();
      final destination = next?.destination ?? located.firstOrNull?.destination;
      final warning = routeError ?? controller.error ?? controller.blocker;
      return PopScope(
        canPop: false,
        child: Dialog.fullscreen(
          child: Scaffold(
            backgroundColor: colors.surfaceContainerLow,
            body: SafeArea(
              child: Column(
                children: [
                  Container(
                    padding: const EdgeInsets.fromLTRB(18, 10, 8, 12),
                    color: colors.surface,
                    child: Row(
                      children: [
                        Icon(Icons.route_outlined, color: colors.primary),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                'Meu Itinerário',
                                style: TextStyle(
                                  color: colors.primary,
                                  fontSize: 20,
                                  fontWeight: FontWeight.w800,
                                ),
                              ),
                              Text(
                                controller.plan?.driverName ??
                                    'Sequência das entregas',
                                style: TextStyle(
                                  color: colors.onSurfaceVariant,
                                  fontSize: 12,
                                ),
                              ),
                            ],
                          ),
                        ),
                        IconButton(
                          tooltip: 'Fechar Itinerário',
                          onPressed: controller.saving || openingRoute
                              ? null
                              : () => Navigator.of(context).pop(),
                          icon: const Icon(Icons.close_rounded),
                        ),
                      ],
                    ),
                  ),
                  Expanded(
                    child: destination == null || !controller.available
                        ? Center(
                            child: Padding(
                              padding: const EdgeInsets.all(24),
                              child: Text(
                                warning ??
                                    'Nenhuma parada com destino marcado.',
                                textAlign: TextAlign.center,
                              ),
                            ),
                          )
                        : widget.mapBuilder?.call(context, controller) ??
                              DeliveryMapCanvas(
                                destination: destination,
                                stops: located
                                    .map((s) => s.destination!)
                                    .toList(),
                                stopNumbers: located
                                    .map((s) => controller.stops.indexOf(s) + 1)
                                    .toList(),
                                fix: controller.fix,
                                route: controller.route,
                                vehicleType: controller.vehicleType,
                                branchLocation: widget
                                    .session
                                    .operation
                                    ?.shift
                                    ?.branchLocation,
                                branchName:
                                    widget.session.operation?.shift?.branchName,
                              ),
                  ),
                  ConstrainedBox(
                    constraints: BoxConstraints(
                      maxHeight: MediaQuery.sizeOf(context).height * .5,
                    ),
                    child: SingleChildScrollView(
                      child: Material(
                        color: colors.surface,
                        child: Padding(
                          padding: const EdgeInsets.fromLTRB(16, 10, 16, 16),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              if (next != null)
                                Container(
                                  padding: const EdgeInsets.all(12),
                                  decoration: BoxDecoration(
                                    color: colors.primary,
                                    borderRadius: BorderRadius.circular(12),
                                  ),
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        'Próxima Parada · #${next.number.toString().padLeft(6, '0')}',
                                        style: TextStyle(
                                          color: colors.onPrimary,
                                          fontSize: 12,
                                          fontWeight: FontWeight.w700,
                                        ),
                                      ),
                                      const SizedBox(height: 4),
                                      Text(
                                        next.customer,
                                        style: TextStyle(
                                          color: colors.onPrimary,
                                          fontWeight: FontWeight.w800,
                                        ),
                                      ),
                                      const SizedBox(height: 4),
                                      Text(
                                        next.address,
                                        style: TextStyle(
                                          color: colors.onPrimary,
                                          fontSize: 12,
                                          height: 1.4,
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                              if (controller.route != null)
                                Padding(
                                  padding: const EdgeInsets.only(top: 8),
                                  child: Text(
                                    '${controller.route!.distanceLabel} · ${controller.route!.durationLabel} · ${controller.stops.length} paradas',
                                    style: TextStyle(
                                      color: colors.primary,
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                ),
                              if (warning != null)
                                Padding(
                                  padding: const EdgeInsets.symmetric(
                                    vertical: 8,
                                  ),
                                  child: Text(
                                    warning,
                                    key: const Key('itinerary-warning'),
                                    style: TextStyle(
                                      color: colors.onSurfaceVariant,
                                      fontSize: 12,
                                      height: 1.5,
                                    ),
                                  ),
                                ),
                              if (controller.loading ||
                                  controller.calculating ||
                                  controller.saving ||
                                  openingRoute)
                                const Padding(
                                  padding: EdgeInsets.symmetric(vertical: 8),
                                  child: LinearProgressIndicator(),
                                ),
                              if (controller.plan != null)
                                ExpansionTile(
                                  initiallyExpanded: true,
                                  tilePadding: EdgeInsets.zero,
                                  title: Text(
                                    'Paradas (${controller.stops.length})',
                                    style: const TextStyle(
                                      fontSize: 14,
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                  subtitle: const Text(
                                    'Você e a central podem ajustar a sequência.',
                                    style: TextStyle(fontSize: 11),
                                  ),
                                  children: [
                                    for (
                                      var i = 0;
                                      i < controller.stops.length;
                                      i++
                                    )
                                      _stop(i),
                                  ],
                                ),
                              if (controller.dirty)
                                const Padding(
                                  padding: EdgeInsets.symmetric(vertical: 6),
                                  child: Text(
                                    'Salve a nova ordem para compartilhá-la com a central e abrir as entregas.',
                                    style: TextStyle(fontSize: 12),
                                  ),
                                ),
                              const SizedBox(height: 12),
                              Column(
                                crossAxisAlignment: CrossAxisAlignment.stretch,
                                spacing: 12,
                                children: [
                                  OutlinedButton.icon(
                                    style: OutlinedButton.styleFrom(
                                      minimumSize: const Size.fromHeight(48),
                                    ),
                                    onPressed:
                                        controller.loading || controller.saving
                                        ? null
                                        : () =>
                                              controller.refresh(discard: true),
                                    icon: const Icon(
                                      Icons.refresh_rounded,
                                      size: 18,
                                    ),
                                    label: Text(
                                      controller.dirty
                                          ? 'Descartar e Atualizar'
                                          : 'Atualizar Paradas',
                                    ),
                                  ),
                                  if (controller.dirty)
                                    FilledButton.icon(
                                      style: FilledButton.styleFrom(
                                        minimumSize: const Size.fromHeight(48),
                                      ),
                                      onPressed:
                                          controller.canEdit &&
                                              !controller.saving &&
                                              !controller.changedElsewhere
                                          ? controller.save
                                          : null,
                                      icon: const Icon(
                                        Icons.save_outlined,
                                        size: 18,
                                      ),
                                      label: const Text('Salvar Ordem'),
                                    )
                                  else
                                    OutlinedButton.icon(
                                      style: OutlinedButton.styleFrom(
                                        minimumSize: const Size.fromHeight(48),
                                      ),
                                      onPressed:
                                          controller.blocker == null &&
                                              !controller.calculating &&
                                              !controller.loading
                                          ? controller.calculate
                                          : null,
                                      icon: const Icon(
                                        Icons.route_outlined,
                                        size: 18,
                                      ),
                                      label: const Text('Recalcular Percurso'),
                                    ),
                                  if (controller.fix == null &&
                                      widget.session.location != null)
                                    TextButton.icon(
                                      style: TextButton.styleFrom(
                                        minimumSize: const Size.fromHeight(48),
                                      ),
                                      onPressed: () =>
                                          widget.session.location!.start(),
                                      icon: const Icon(
                                        Icons.gps_fixed_rounded,
                                        size: 18,
                                      ),
                                      label: const Text('Ativar GPS'),
                                    ),
                                ],
                              ),
                              const Padding(
                                padding: EdgeInsets.only(top: 12),
                                child: Text(
                                  'Estimativa sem trânsito em tempo real · Geoapify',
                                  style: TextStyle(fontSize: 10),
                                ),
                              ),
                            ],
                          ),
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
  Widget _stop(int index) {
    final stop = controller.stops[index],
        colors = Theme.of(context).colorScheme;
    return Padding(
      key: ValueKey('itinerary-stop-${stop.dispatchId}'),
      padding: const EdgeInsets.only(bottom: 8),
      child: Material(
        color: colors.surface,
        shape: RoundedRectangleBorder(
          side: BorderSide(color: colors.outlineVariant),
          borderRadius: BorderRadius.circular(12),
        ),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: canOpenRoute ? () => openStop(stop) : null,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(10, 8, 4, 8),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Container(
                  width: 26,
                  height: 26,
                  alignment: Alignment.center,
                  decoration: BoxDecoration(
                    color: colors.primary,
                    borderRadius: BorderRadius.circular(7),
                  ),
                  child: Text(
                    '${index + 1}',
                    style: TextStyle(
                      color: colors.onPrimary,
                      fontWeight: FontWeight.w700,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        '#${stop.number.toString().padLeft(6, '0')} · ${stop.customer}',
                        style: const TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                      Text(
                        'Viagem ${stop.tripNumber} · ${stop.status == 'in_delivery' ? 'Em Entrega' : 'Atribuído'}',
                        style: const TextStyle(fontSize: 11),
                      ),
                      Text(
                        stop.address,
                        style: TextStyle(
                          fontSize: 11,
                          color: colors.onSurfaceVariant,
                          height: 1.4,
                        ),
                      ),
                      if (stop.destination == null)
                        const Text(
                          'Destino não marcado',
                          style: TextStyle(
                            fontSize: 11,
                            color: Color(0xFF805A10),
                          ),
                        ),
                      if (stop.pendingCargo.isNotEmpty)
                        const Text(
                          'Pendência de Carga',
                          style: TextStyle(
                            fontSize: 11,
                            color: Color(0xFF805A10),
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                      for (final line in stop.pendingCargo)
                        Text(
                          line,
                          style: const TextStyle(fontSize: 11, height: 1.4),
                        ),
                    ],
                  ),
                ),
                Column(
                  children: [
                    IconButton(
                      tooltip:
                          'Ver Rota do Pedido #${stop.number.toString().padLeft(6, '0')} · Viagem ${stop.tripNumber}',
                      onPressed: canOpenRoute ? () => openStop(stop) : null,
                      visualDensity: VisualDensity.compact,
                      icon: Icon(
                        Icons.map_outlined,
                        size: 20,
                        color: colors.primary,
                      ),
                    ),
                    IconButton(
                      tooltip: 'Subir parada ${index + 1}',
                      onPressed:
                          controller.canEdit &&
                              !controller.saving &&
                              !openingRoute &&
                              index > 0
                          ? () => controller.move(index, -1)
                          : null,
                      visualDensity: VisualDensity.compact,
                      icon: const Icon(Icons.arrow_upward_rounded, size: 18),
                    ),
                    IconButton(
                      tooltip: 'Descer parada ${index + 1}',
                      onPressed:
                          controller.canEdit &&
                              !controller.saving &&
                              !openingRoute &&
                              index < controller.stops.length - 1
                          ? () => controller.move(index, 1)
                          : null,
                      visualDensity: VisualDensity.compact,
                      icon: const Icon(Icons.arrow_downward_rounded, size: 18),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    controller.dispose();
    super.dispose();
  }
}
