import 'dart:async';

import 'package:material_ui/material_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import 'delivery_map_canvas.dart';
import 'delivery_route_controller.dart';
import 'session.dart';

typedef DeliveryMapBuilder = Widget Function(
  BuildContext context,
  DeliveryRouteController controller,
);

Future<void> showDeliveryRoute(
  BuildContext context,
  DriverSession session,
  String orderId,
  String dispatchId, {
  DeliveryMapBuilder? mapBuilder,
  Future<bool> Function(Uri url)? launchNavigation,
}) => showDialog<void>(
  context: context,
  useSafeArea: false,
  barrierDismissible: false,
  builder: (_) => DeliveryRoutePage(
    session: session,
    orderId: orderId,
    dispatchId: dispatchId,
    mapBuilder: mapBuilder,
    launchNavigation: launchNavigation,
  ),
);

class DeliveryRoutePage extends StatefulWidget {
  const DeliveryRoutePage({
    super.key,
    required this.session,
    required this.orderId,
    required this.dispatchId,
    this.mapBuilder,
    this.launchNavigation,
  });
  final DriverSession session;
  final String orderId, dispatchId;
  final DeliveryMapBuilder? mapBuilder;
  final Future<bool> Function(Uri url)? launchNavigation;
  @override
  State<DeliveryRoutePage> createState() => _DeliveryRoutePageState();
}

class _DeliveryRoutePageState extends State<DeliveryRoutePage>
    with WidgetsBindingObserver {
  late final DeliveryRouteController controller;
  String? navigationError, startError;
  bool launching = false, starting = false;
  @override
  void initState() {
    super.initState();
    controller = DeliveryRouteController(
      widget.session,
      widget.orderId,
      widget.dispatchId,
    );
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) =>
      controller.setForeground(state == AppLifecycleState.resumed);
  Future<void> startDelivery() async {
    final order = controller.order;
    if (starting ||
        !controller.available ||
        order == null ||
        order.dispatchStatus != 'assigned' ||
        widget.session.deliveryActionBlocker(order) != null) {
      return;
    }
    setState(() {
      starting = true;
      startError = null;
    });
    final saved = await widget.session.recordDelivery(order);
    if (!mounted) return;
    setState(() {
      starting = false;
      if (!saved) {
        startError = widget.session.error ?? 'Não foi possível iniciar a entrega. Atualize os pedidos e tente novamente.';
      }
    });
  }

  Future<void> navigate(String provider) async {
    final destination = controller.destination;
    if (destination == null || launching) return;
    setState(() {
      launching = true;
      navigationError = null;
    });
    try {
      final url = deliveryNavigationUrl(provider, destination);
      final opened =
          await (widget.launchNavigation?.call(url) ??
              launchUrl(url, mode: LaunchMode.externalApplication));
      if (!opened && mounted) {
        setState(
          () => navigationError = 'Não foi possível abrir a navegação. Confira se há um aplicativo ou navegador disponível.',
        );
      }
    } catch (_) {
      if (mounted) {
        setState(
          () => navigationError =
              'Não foi possível abrir a navegação. Tente novamente.',
        );
      }
    } finally {
      if (mounted) setState(() => launching = false);
    }
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: controller,
    builder: (context, _) {
      final colors = Theme.of(context).colorScheme,
          order = controller.available ? controller.order : null;
      final route = controller.route, destination = controller.destination;
      final pending = widget.session.hasPending(widget.dispatchId);
      final actionBlocker = order?.dispatchStatus == 'assigned'
          ? widget.session.deliveryActionBlocker(order!)
          : null;
      final warning =
          startError ??
          navigationError ??
          (pending ? widget.session.syncError : null) ??
          actionBlocker ??
          controller.blocker ??
          controller.error;
      return PopScope(
        canPop: false,
        child: Dialog.fullscreen(
          child: Scaffold(
            backgroundColor: colors.surfaceContainerLow,
            body: SafeArea(
              child: Column(
                children: [
                  Container(
                    padding: const EdgeInsets.fromLTRB(20, 10, 8, 14),
                    decoration: BoxDecoration(
                      color: colors.surface,
                      border: Border(
                        bottom: BorderSide(color: colors.outlineVariant),
                      ),
                    ),
                    child: Row(
                      children: [
                        Icon(Icons.route_rounded, color: colors.primary),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                'Rota da Entrega',
                                style: TextStyle(
                                  color: colors.primary,
                                  fontSize: 20,
                                  fontWeight: FontWeight.w800,
                                ),
                              ),
                              if (order != null)
                                Text(
                                  '#${order.number.toString().padLeft(6, '0')} · ${order.customer}',
                                  maxLines: 2,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(
                                    color: colors.onSurfaceVariant,
                                    fontSize: 12,
                                    height: 1.5,
                                  ),
                                ),
                            ],
                          ),
                        ),
                        IconButton(
                          tooltip: 'Fechar Mapa',
                          onPressed: starting
                              ? null
                              : () => Navigator.of(context).pop(),
                          icon: const Icon(Icons.close_rounded),
                        ),
                      ],
                    ),
                  ),
                  Expanded(
                    child: destination == null
                        ? Center(
                            child: Padding(
                              padding: const EdgeInsets.all(24),
                              child: Column(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  Icon(
                                    Icons.location_off_outlined,
                                    size: 42,
                                    color: colors.onSurfaceVariant,
                                  ),
                                  const SizedBox(height: 12),
                                  Text(
                                    controller.blocker ??
                                        'Destino indisponível.',
                                    textAlign: TextAlign.center,
                                  ),
                                ],
                              ),
                            ),
                          )
                        : widget.mapBuilder?.call(context, controller) ??
                              DeliveryMapCanvas(
                                key: ValueKey(
                                  '${destination.latitude}:${destination.longitude}:${destination.version}',
                                ),
                                destination: destination,
                                fix: controller.fix,
                                route: route,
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
                      maxHeight: MediaQuery.sizeOf(context).height * .43,
                    ),
                    child: SingleChildScrollView(
                      child: Container(
                        padding: const EdgeInsets.fromLTRB(16, 12, 16, 14),
                        decoration: BoxDecoration(
                          color: colors.surface,
                          border: Border(
                            top: BorderSide(color: colors.outlineVariant),
                          ),
                        ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            if (order != null) ...[
                              Text(
                                'Viagem ${order.dispatchNumber ?? '—'} · ${order.statusLabel}',
                                style: TextStyle(
                                  color: colors.primary,
                                  fontWeight: FontWeight.w700,
                                ),
                              ),
                              const SizedBox(height: 12),
                              if (order.dispatchStatus == 'assigned') ...[
                                FilledButton.icon(
                                  key: const Key('route-start-delivery'),
                                  style: FilledButton.styleFrom(
                                    minimumSize: const Size.fromHeight(52),
                                  ),
                                  onPressed: starting || actionBlocker != null
                                      ? null
                                      : startDelivery,
                                  icon: const Icon(
                                    Icons.local_shipping_outlined,
                                    size: 20,
                                  ),
                                  label: Text(
                                    starting
                                        ? 'Registrando…'
                                        : order.actionLabel,
                                  ),
                                ),
                                const SizedBox(height: 12),
                              ],
                              if (pending) ...[
                                const Text(
                                  'Início salvo no aparelho. Aguardando sincronização com a central.',
                                  style: TextStyle(fontSize: 12, height: 1.5),
                                ),
                                if (widget.session.syncError != null)
                                  TextButton.icon(
                                    onPressed:
                                        widget.session.busy ||
                                            widget.session.syncing
                                        ? null
                                        : () => widget.session.syncDeliveries(
                                            retry: true,
                                          ),
                                    icon: const Icon(
                                      Icons.sync_rounded,
                                      size: 18,
                                    ),
                                    label: const Text('Sincronizar Registros'),
                                  ),
                                const SizedBox(height: 12),
                              ],
                            ],
                            if (route != null) ...[
                              Text(
                                '${route.distanceLabel} · ${route.durationLabel}',
                                style: TextStyle(
                                  color: colors.primary,
                                  fontWeight: FontWeight.w800,
                                  fontSize: 20,
                                ),
                              ),
                              const SizedBox(height: 4),
                              Text(
                                'Estimativa sem trânsito em tempo real · Geoapify',
                                style: TextStyle(
                                  fontSize: 11,
                                  color: colors.onSurfaceVariant,
                                ),
                              ),
                              Text(
                                'Último cálculo: ${route.calculatedAt.toLocal().hour.toString().padLeft(2, '0')}:${route.calculatedAt.toLocal().minute.toString().padLeft(2, '0')}',
                                style: TextStyle(
                                  fontSize: 11,
                                  color: colors.onSurfaceVariant,
                                ),
                              ),
                            ],
                            if (controller.fix?.mocked == true)
                              const Padding(
                                padding: EdgeInsets.only(top: 5),
                                child: Text(
                                  'Localização simulada',
                                  style: TextStyle(
                                    color: Color(0xFF805A10),
                                    fontSize: 12,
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
                                  key: const Key('route-warning'),
                                  style: TextStyle(
                                    color: colors.onSurfaceVariant,
                                    fontSize: 12,
                                    height: 1.5,
                                  ),
                                ),
                              ),
                            if (controller.loading)
                              const Padding(
                                padding: EdgeInsets.symmetric(vertical: 8),
                                child: Row(
                                  children: [
                                    SizedBox(
                                      width: 16,
                                      height: 16,
                                      child: CircularProgressIndicator(
                                        strokeWidth: 2,
                                      ),
                                    ),
                                    SizedBox(width: 10),
                                    Text(
                                      'Calculando rota…',
                                      style: TextStyle(fontSize: 12),
                                    ),
                                  ],
                                ),
                              ),
                            if (order != null &&
                                destination != null &&
                                controller.fix == null &&
                                widget.session.location != null)
                              OutlinedButton.icon(
                                onPressed: () =>
                                    widget.session.location!.start(),
                                icon: const Icon(Icons.gps_fixed_rounded),
                                label: const Text('Ativar GPS'),
                              ),
                            if (destination != null) ...[
                              TextButton.icon(
                                onPressed:
                                    controller.loading ||
                                        controller.blocker != null
                                    ? null
                                    : controller.calculate,
                                icon: const Icon(
                                  Icons.refresh_rounded,
                                  size: 18,
                                ),
                                label: const Text('Recalcular Rota'),
                              ),
                              const Text(
                                'Orientação por voz',
                                style: TextStyle(
                                  fontSize: 12,
                                  fontWeight: FontWeight.w700,
                                ),
                              ),
                              const SizedBox(height: 8),
                              Row(
                                children: [
                                  Expanded(
                                    child: FilledButton.icon(
                                      onPressed: launching
                                          ? null
                                          : () => navigate('google'),
                                      icon: const Icon(
                                        Icons.navigation_outlined,
                                        size: 18,
                                      ),
                                      label: const Text('Google Maps'),
                                    ),
                                  ),
                                  const SizedBox(width: 8),
                                  Expanded(
                                    child: OutlinedButton.icon(
                                      onPressed: launching
                                          ? null
                                          : () => navigate('waze'),
                                      icon: const Icon(
                                        Icons.directions_outlined,
                                        size: 18,
                                      ),
                                      label: const Text('Waze'),
                                    ),
                                  ),
                                ],
                              ),
                              const SizedBox(height: 6),
                              Text(
                                'Abre o aplicativo ou navegador com o destino da entrega.',
                                style: TextStyle(
                                  color: colors.onSurfaceVariant,
                                  fontSize: 10,
                                  height: 1.4,
                                ),
                              ),
                            ],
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
  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    controller.dispose();
    super.dispose();
  }
}
