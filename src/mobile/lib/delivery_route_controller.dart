import 'dart:async';
import 'dart:math';

import 'package:flutter/foundation.dart';

import 'data/driver_api.dart';
import 'data/models.dart';
import 'data/route_models.dart';
import 'location_tracker.dart';
import 'session.dart';

class DeliveryRouteController extends ChangeNotifier {
  DeliveryRouteController(
    this.session,
    this.orderId,
    this.dispatchId, {
    DateTime Function()? now,
  }) : now = now ?? DateTime.now {
    _key = contextKey;
    session.addListener(_changed);
    _timer = Timer.periodic(const Duration(seconds: 5), (_) => _tick());
    scheduleMicrotask(_tick);
  }
  final DriverSession session;
  final String orderId, dispatchId;
  final DateTime Function() now;
  late Object _key;
  Timer? _timer;
  DateTime? _attemptedAt;
  int _generation = 0;
  bool _disposed = false,
      _foreground = true,
      _automatic = true,
      _denied = false;
  bool loading = false;
  String? error;
  DeliveryRoute? route;
  DriverOrder? get order => session.visibleOperation?.orders
      .where((o) => o.id == orderId && o.dispatchId == dispatchId)
      .firstOrNull;
  bool get available =>
      session.canOperate &&
      session.person != null &&
      session.company != null &&
      session.branch != null &&
      session.operation?.shift?.status == 'open' &&
      order != null &&
      (order!.dispatchStatus == 'assigned' ||
          order!.dispatchStatus == 'in_delivery');
  DeliveryDestination? get destination =>
      available && !_denied ? order?.destination : null;
  DriverFix? get fix => available && !_denied ? session.location?.latest : null;
  String get vehicleType => session.operation?.shift?.vehicleType ?? 'other';
  Object get contextKey => (
    session.person?.id,
    session.company?.id,
    session.branch?.id,
    session.operation?.shift?.id,
    available,
    order?.destination?.latitude,
    order?.destination?.longitude,
    order?.destination?.version,
    vehicleType,
  );
  String? get blocker => !available || _denied
      ? 'Esta viagem não está mais disponível. Atualize os pedidos ou fale com a central.'
      : destination == null
      ? 'A central ainda não marcou o destino desta entrega.'
      : fix == null
      ? 'Ative o GPS e aguarde uma localização recente para calcular a rota.'
      : session.location?.lastSent == null
      ? 'Enviando a primeira localização para a central…'
      : session.offline
      ? 'Sem conexão. ${route == null ? 'Conecte-se para calcular a rota.' : 'Exibindo a última rota calculada.'}'
      : null;
  void _changed() {
    if (_disposed) return;
    if (_key != contextKey) {
      _key = contextKey;
      _generation++;
      route = null;
      loading = false;
      error = null;
      _denied = false;
      _attemptedAt = null;
      _automatic = true;
    }
    notifyListeners();
    _tick();
  }

  void setForeground(bool value) {
    _foreground = value;
    if (value) _tick();
  }

  void _tick() {
    if (_disposed ||
        !_foreground ||
        !_automatic ||
        loading ||
        blocker != null) {
      return;
    }
    if (_attemptedAt != null &&
        now().difference(_attemptedAt!) < const Duration(seconds: 30)) {
      return;
    }
    if (route == null ||
        _meters(route!.origin, RoutePoint(fix!.latitude, fix!.longitude)) >=
            100) {
      unawaited(calculate());
    }
  }

  Future<void> calculate() async {
    if (_disposed || !_foreground || loading || blocker != null) return;
    _automatic = true;
    loading = true;
    error = null;
    _attemptedAt = now();
    final generation = ++_generation,
        key = _key,
        destinationAtRequest = destination;
    notifyListeners();
    try {
      final result = await session.loadDeliveryRoute(orderId, dispatchId);
      if (_disposed ||
          generation != _generation ||
          key != contextKey ||
          !available) {
        return;
      }
      if (result.destination != destinationAtRequest) {
        throw const ApiFailure(
          'O destino mudou. Atualize os pedidos e abra a rota novamente.',
        );
      }
      route = result;
    } catch (failure) {
      if (_disposed || generation != _generation) return;
      _automatic = false;
      if (failure is ApiFailure && [401, 403, 404].contains(failure.status)) {
        _denied = true;
        route = null;
      }
      error = failure is ApiFailure
          ? failure.status == 503
                ? 'O cálculo de rotas está indisponível. Tente novamente.'
                : failure.message
          : 'Não foi possível carregar a rota. Tente novamente.';
    } finally {
      if (!_disposed && generation == _generation) {
        loading = false;
        notifyListeners();
      }
    }
  }

  static double _meters(RoutePoint a, RoutePoint b) {
    const rad = pi / 180;
    final lat = (b.latitude - a.latitude) * rad,
        lon = (b.longitude - a.longitude) * rad;
    final h =
        pow(sin(lat / 2), 2) +
        cos(a.latitude * rad) * cos(b.latitude * rad) * pow(sin(lon / 2), 2);
    return 6371000 * 2 * asin(sqrt(h.clamp(0, 1)));
  }

  @override
  void dispose() {
    _disposed = true;
    _generation++;
    _timer?.cancel();
    session.removeListener(_changed);
    super.dispose();
  }
}

Uri deliveryNavigationUrl(String provider, RoutePoint destination) {
  if (!destination.valid) throw ArgumentError('Destino inválido.');
  final point = '${destination.latitude},${destination.longitude}';
  return provider == 'waze'
      ? Uri.https('www.waze.com', '/ul', {
          'll': point,
          'navigate': 'yes',
          'utm_source': 'onentrega',
        })
      : Uri.https('www.google.com', '/maps/dir/', {
          'api': '1',
          'destination': point,
          'travelmode': 'driving',
          'dir_action': 'navigate',
        });
}
