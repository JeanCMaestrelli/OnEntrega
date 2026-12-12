import 'dart:async';
import 'dart:math';

import 'package:material_ui/material_ui.dart';
import 'package:maplibre_gl/maplibre_gl.dart';

import 'data/route_models.dart';
import 'location_tracker.dart';
import 'vehicle_icon.dart';

class DeliveryMapCanvas extends StatefulWidget {
  const DeliveryMapCanvas({
    super.key,
    required this.destination,
    required this.fix,
    required this.route,
    required this.vehicleType,
    this.branchLocation,
    this.branchName,
    this.stops = const [],
    this.stopNumbers = const [],
  });
  final RoutePoint destination;
  final RoutePoint? branchLocation;
  final String? branchName;
  final DriverFix? fix;
  final DeliveryRoute? route;
  final String vehicleType;
  final List<RoutePoint> stops;
  final List<int> stopNumbers;
  @override
  State<DeliveryMapCanvas> createState() => DeliveryMapCanvasState();
}

class DeliveryMapCanvasState extends State<DeliveryMapCanvas> {
  MapLibreMapController? _map;
  bool _ready = false,
      _updating = false,
      _dirty = false,
      _following = false,
      _failed = false;
  bool _projecting = false;
  int _projectionRevision = 0;
  List<({Point position, bool driver, bool branch, String number})> _pins = [];
  DeliveryRoute? _drawnRoute;
  Timer? _timeout;
  static const _empty = {'type': 'FeatureCollection', 'features': <Object>[]};
  @override
  void initState() {
    super.initState();
    _timeout = Timer(const Duration(seconds: 15), () {
      if (mounted && !_ready) setState(() => _failed = true);
    });
  }

  LatLng _latLng(RoutePoint p) => LatLng(p.latitude, p.longitude);
  Future<void> fit() async {
    final map = _map;
    if (!_ready || map == null) return;
    final points = [
      widget.destination,
      ...widget.stops,
      if (widget.branchLocation != null) widget.branchLocation!,
      if (widget.fix != null)
        RoutePoint(widget.fix!.latitude, widget.fix!.longitude),
      ...?widget.route?.lines.expand((line) => line),
    ];
    var south = points.first.latitude,
        north = south,
        west = points.first.longitude,
        east = west;
    for (final p in points) {
      south = min(south, p.latitude);
      north = max(north, p.latitude);
      west = min(west, p.longitude);
      east = max(east, p.longitude);
    }
    try {
      await map.animateCamera(
        points.length == 1 || south == north && east == west
            ? CameraUpdate.newLatLngZoom(_latLng(widget.destination), 16)
            : CameraUpdate.newLatLngBounds(
                LatLngBounds(
                  southwest: LatLng(south, west),
                  northeast: LatLng(north, east),
                ),
                left: 55,
                right: 55,
                top: 60,
                bottom: 55,
              ),
      );
    } catch (_) {
      /* The native surface may have been disposed. */
    }
  }

  Future<void> _styleLoaded() async {
    final map = _map;
    if (map == null) return;
    try {
      await map.addGeoJsonSource('delivery-route', _empty);
      await map.addLineLayer(
        'delivery-route',
        'delivery-route-outline',
        const LineLayerProperties(
          lineColor: '#ffffff',
          lineWidth: 8,
          lineJoin: 'round',
          lineCap: 'round',
        ),
      );
      await map.addLineLayer(
        'delivery-route',
        'delivery-route-line',
        const LineLayerProperties(
          lineColor: '#2276cc',
          lineWidth: 5,
          lineJoin: 'round',
          lineCap: 'round',
        ),
      );
      if (!mounted) return;
      _timeout?.cancel();
      setState(() {
        _ready = true;
        _failed = false;
      });
      await _sync();
      await fit();
    } catch (_) {
      if (mounted) setState(() => _failed = true);
    }
  }

  // Project all markers in one native call. Flutter draws shared icons/numbers without sprite or glyph dependencies.
  Future<void> _projectPins() async {
    if (!_ready || _map == null || !mounted) return;
    final requested = ++_projectionRevision;
    if (_projecting) return;
    _projecting = true;
    var revision = requested;
    try {
      do {
        revision = _projectionRevision;
        final destinations = widget.stops.isEmpty
            ? [widget.destination]
            : widget.stops;
        final fix = widget.fix;
        final points = [
          ...destinations.map(_latLng),
          if (fix != null) LatLng(fix.latitude, fix.longitude),
          if (widget.branchLocation != null) _latLng(widget.branchLocation!),
        ];
        final numbers = [
          for (var i = 0; i < destinations.length; i++)
            widget.stops.isEmpty
                ? ''
                : '${i < widget.stopNumbers.length ? widget.stopNumbers[i] : i + 1}',
        ];
        final projected = await _map!.toScreenLocationBatch(points);
        if (!mounted || !_ready) return;
        if (revision == _projectionRevision &&
            projected.length == points.length) {
          setState(
            () => _pins = [
              for (var i = 0; i < projected.length; i++)
                (
                  position: projected[i],
                  driver: fix != null && i == destinations.length,
                  branch:
                      widget.branchLocation != null && i == points.length - 1,
                  number: i < numbers.length ? numbers[i] : '',
                ),
            ],
          );
        }
      } while (mounted && _ready && revision != _projectionRevision);
    } catch (_) {
      /* Camera callbacks may race native surface disposal. */
    } finally {
      _projecting = false;
    }
  }

  Future<void> _sync() async {
    if (!_ready || _map == null || !mounted) return;
    _dirty = true;
    if (_updating) return;
    _updating = true;
    try {
      while (_dirty && mounted) {
        _dirty = false;
        if (!identical(_drawnRoute, widget.route)) {
          final route = widget.route;
          await _map!.setGeoJsonSource(
            'delivery-route',
            route == null
                ? _empty
                : {
                    'type': 'Feature',
                    'properties': <String, Object>{},
                    'geometry': {
                      'type': 'MultiLineString',
                      'coordinates': route.lines
                          .map(
                            (line) => line
                                .map((p) => [p.longitude, p.latitude])
                                .toList(),
                          )
                          .toList(),
                    },
                  },
          );
          _drawnRoute = route;
        }
        await _projectPins();
        final fix = widget.fix;
        if (_following && fix != null) {
          await _map!.animateCamera(
            CameraUpdate.newLatLngZoom(LatLng(fix.latitude, fix.longitude), 16),
            duration: const Duration(milliseconds: 500),
          );
        }
      }
    } catch (_) {
      if (mounted) setState(() => _failed = true);
    } finally {
      _updating = false;
    }
  }

  @override
  void didUpdateWidget(covariant DeliveryMapCanvas oldWidget) {
    super.didUpdateWidget(oldWidget);
    unawaited(_sync());
    if (oldWidget.route == null && widget.route != null) unawaited(fit());
  }

  Widget _pin(
    ({Point position, bool driver, bool branch, String number}) pin,
    int index,
  ) => Positioned(
    left: pin.position.x.toDouble() - (pin.driver || pin.branch ? 18 : 16),
    top: pin.position.y.toDouble() - (pin.driver || pin.branch ? 18 : 34),
    child: IgnorePointer(
      child: SizedBox(
        key: Key(
          pin.branch
              ? 'delivery-map-branch'
              : pin.driver
              ? 'delivery-map-driver'
              : 'delivery-map-stop-$index',
        ),
        width: pin.driver || pin.branch ? 36 : 32,
        height: 36,
        child: pin.branch
            ? Stack(
                clipBehavior: Clip.none,
                children: [
                  Container(
                    width: 36,
                    height: 36,
                    decoration: BoxDecoration(
                      color: const Color(0xFF145343),
                      borderRadius: BorderRadius.circular(10),
                      border: Border.all(color: Colors.white, width: 2),
                      boxShadow: const [
                        BoxShadow(color: Color(0x33000000), blurRadius: 5),
                      ],
                    ),
                    alignment: Alignment.center,
                    child: const Icon(
                      Icons.storefront_outlined,
                      size: 23,
                      color: Colors.white,
                    ),
                  ),
                  Positioned(
                    bottom: 42,
                    left: -70,
                    width: 176,
                    child: Center(
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 3,
                        ),
                        decoration: BoxDecoration(
                          color: Colors.white,
                          borderRadius: BorderRadius.circular(6),
                          border: Border.all(color: const Color(0xFFD3E1DC)),
                        ),
                        child: Text(
                          'Filial · ${widget.branchName ?? 'Base'}',
                          maxLines: 2,
                          textAlign: TextAlign.center,
                          style: const TextStyle(
                            color: Color(0xFF183C38),
                            fontSize: 10,
                            height: 1.4,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                      ),
                    ),
                  ),
                ],
              )
            : pin.driver
            ? Container(
                decoration: BoxDecoration(
                  color: const Color(0xFF176B55),
                  borderRadius: BorderRadius.circular(10),
                  border: Border.all(color: Colors.white, width: 2),
                  boxShadow: const [
                    BoxShadow(color: Color(0x33000000), blurRadius: 5),
                  ],
                ),
                alignment: Alignment.center,
                child: VehicleIcon(
                  type: widget.vehicleType,
                  size: 24,
                  color: Colors.white,
                ),
              )
            : Stack(
                alignment: Alignment.topCenter,
                children: [
                  const Icon(Icons.location_on, color: Colors.white, size: 36),
                  const Icon(
                    Icons.location_on_outlined,
                    color: Color(0xFF176B55),
                    size: 36,
                  ),
                  if (pin.number.isNotEmpty)
                    Positioned(
                      top: 6,
                      child: Container(
                        color: Colors.white,
                        padding: const EdgeInsets.symmetric(horizontal: 1),
                        child: Text(
                          pin.number,
                          style: const TextStyle(
                            color: Color(0xFF176B55),
                            fontSize: 11,
                            height: 1,
                            fontWeight: FontWeight.w800,
                          ),
                        ),
                      ),
                    ),
                ],
              ),
      ),
    ),
  );

  @override
  Widget build(BuildContext context) => Stack(
    clipBehavior: Clip.hardEdge,
    children: [
      MapLibreMap(
        styleString: 'https://tiles.openfreemap.org/styles/liberty',
        initialCameraPosition: CameraPosition(
          target: _latLng(widget.destination),
          zoom: 14,
        ),
        onMapCreated: (controller) => _map = controller,
        onStyleLoadedCallback: _styleLoaded,
        trackCameraPosition: true,
        onCameraMove: (_) => unawaited(_projectPins()),
        onCameraIdle: () => unawaited(_projectPins()),
        myLocationEnabled: false,
        compassEnabled: false,
        rotateGesturesEnabled: false,
        tiltGesturesEnabled: false,
        attributionButtonPosition: AttributionButtonPosition.bottomLeft,
      ),
      for (var i = 0; i < _pins.length; i++) _pin(_pins[i], i),
      Positioned(
        top: 12,
        right: 12,
        child: Column(
          children: [
            IconButton.filledTonal(
              tooltip: 'Ver Rota Completa',
              onPressed: _ready
                  ? () {
                      setState(() => _following = false);
                      unawaited(fit());
                    }
                  : null,
              icon: const Icon(Icons.fit_screen_rounded),
            ),
            const SizedBox(height: 8),
            IconButton.filledTonal(
              tooltip: _following
                  ? 'Parar de Acompanhar'
                  : 'Acompanhar Minha Posição',
              onPressed: _ready && widget.fix != null
                  ? () {
                      setState(() => _following = !_following);
                      unawaited(_sync());
                    }
                  : null,
              icon: Icon(
                _following
                    ? Icons.gps_fixed_rounded
                    : Icons.my_location_rounded,
              ),
            ),
          ],
        ),
      ),
      if (_failed || !_ready)
        Positioned(
          left: 12,
          right: 66,
          top: 12,
          child: Card(
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Text(
                _failed
                    ? 'Não foi possível carregar o mapa. Confira a conexão. Você ainda pode abrir a navegação abaixo.'
                    : 'Carregando mapa…',
                style: const TextStyle(fontSize: 12),
              ),
            ),
          ),
        ),
    ],
  );
  @override
  void dispose() {
    _timeout?.cancel();
    _ready = false;
    _projectionRevision++;
    super.dispose();
  }
}
