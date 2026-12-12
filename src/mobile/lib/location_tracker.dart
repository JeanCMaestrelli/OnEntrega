import 'dart:async';

import 'package:flutter/foundation.dart';

import 'data/driver_notice.dart';

const locationUpdateInterval = Duration(seconds: 10);
const locationCaptureInterval = Duration(seconds: 2);

abstract class LiveLocationChannel extends ChangeNotifier {
  VoidCallback? onItineraryChanged;
  void Function(DriverNotice)? onDriverNotice;
  bool get connected;
  void updateScope(TrackingScope? scope);
  Future<void> send(TrackingScope scope, DriverFix fix);
}

class LocationAccessDenied implements Exception {}

class DriverFix {
  const DriverFix(
    this.latitude,
    this.longitude,
    this.accuracy,
    this.capturedAt, {
    this.mocked = false,
  });
  final double latitude, longitude, accuracy;
  final DateTime capturedAt;
  final bool mocked;
  bool valid(DateTime now) =>
      latitude.isFinite &&
      longitude.isFinite &&
      accuracy.isFinite &&
      latitude.abs() <= 90 &&
      longitude.abs() <= 180 &&
      accuracy >= 0 &&
      accuracy <= 1000 &&
      now.difference(capturedAt) <= const Duration(minutes: 2) &&
      capturedAt.difference(now) <= const Duration(seconds: 15);
}

abstract interface class LocationSource {
  Future<bool> ready({required bool requestPermission});
  Stream<DriverFix> fixes();
}

typedef TrackingScope = ({
  String userId,
  String companyId,
  String branchId,
  String shiftId,
});

class DriverLocationTracker extends ChangeNotifier {
  DriverLocationTracker(
    this.source, {
    required this.send,
    this.live,
    DateTime Function()? now,
  }) : now = now ?? DateTime.now {
    live?.addListener(_liveChanged);
  }
  final LocationSource source;
  final Future<void> Function(TrackingScope scope, DriverFix fix) send;
  final DateTime Function() now;
  final LiveLocationChannel? live;
  void _liveChanged() {
    if (!_disposed && active) unawaited(upload());
  }

  TrackingScope? _scope;
  StreamSubscription<DriverFix>? _subscription;
  Timer? _timer;
  DriverFix? _latest;
  DriverFix? get latest =>
      active && _latest?.valid(now()) == true ? _latest : null;
  DateTime? _sentAt;
  DateTime? _acknowledgedAt;
  int _revision = 0;
  bool _disposed = false, _sending = false, _starting = false;
  bool foreground = true, active = false;
  String message = 'Ative a localização para aparecer no mapa da central.';
  DateTime? lastSent;

  void suspend(String reason) {
    if (_disposed) return;
    _revision++;
    active = false;
    live?.updateScope(null);
    _latest = null;
    _timer?.cancel();
    _timer = null;
    unawaited(_subscription?.cancel());
    _subscription = null;
    message = reason;
    notifyListeners();
  }

  void updateScope(TrackingScope? value) {
    if (_disposed || value == _scope) return;
    _scope = value;
    _revision++;
    _latest = null;
    _sentAt = null;
    _acknowledgedAt = null;
    live?.updateScope(null);
    lastSent = null;
    _timer?.cancel();
    _timer = null;
    unawaited(_subscription?.cancel());
    _subscription = null;
    active = false;
    message = value == null
        ? 'Localização disponível durante o turno.'
        : 'Ative a localização para aparecer no mapa da central.';
    // No permission dialog during login. A previously authorized app can resume tracking.
    if (value != null && foreground) unawaited(start(requestPermission: false));
  }

  Future<void> start({bool requestPermission = true}) async {
    if (_disposed || _scope == null || _starting || active || !foreground) {
      return;
    }
    final revision = _revision;
    _starting = true;
    try {
      final ready = await source.ready(requestPermission: requestPermission);
      if (_disposed || revision != _revision || !foreground) return;
      if (!ready) {
        message = 'Permita a localização e ligue o GPS para aparecer no mapa.';
        return;
      }
      active = true;
      live?.updateScope(_scope);
      message = 'Buscando localização do GPS…';
      _subscription = source.fixes().listen(
        (fix) {
          if (_disposed || revision != _revision || !fix.valid(now())) return;
          if (_latest != null && !fix.capturedAt.isAfter(_latest!.capturedAt)) {
            return;
          }
          _latest = fix;
          notifyListeners();
          unawaited(upload());
        },
        onError: (Object failure) {
          if (kDebugMode) debugPrint('GPS indisponível: $failure');
          if (_disposed || revision != _revision) return;
          _revision++;
          active = false;
          live?.updateScope(null);
          _latest = null;
          _timer?.cancel();
          unawaited(_subscription?.cancel());
          _subscription = null;
          message =
              'GPS indisponível. Confira as permissões e tente novamente.';
          notifyListeners();
        },
        onDone: () {
          if (_disposed || revision != _revision) return;
          active = false;
          live?.updateScope(null);
          _timer?.cancel();
          message = 'Localização interrompida. Toque em Ativar GPS.';
          notifyListeners();
        },
      );
      _timer = Timer.periodic(
        locationUpdateInterval,
        (_) => unawaited(upload()),
      );
    } catch (_) {
      if (!_disposed && revision == _revision) {
        message = 'Não foi possível ativar o GPS. Tente novamente.';
      }
    } finally {
      _starting = false;
      if (!_disposed) notifyListeners();
      if (!_disposed &&
          revision != _revision &&
          _scope != null &&
          foreground &&
          !active) {
        unawaited(start(requestPermission: false));
      }
    }
  }

  Future<void> upload() async {
    final scope = _scope, fix = _latest, revision = _revision;
    if (!_disposed && active && fix != null && !fix.valid(now())) {
      if (message != 'Aguardando nova leitura do GPS…') {
        message = 'Aguardando nova leitura do GPS…';
        notifyListeners();
      }
      return;
    }
    if (_disposed ||
        !active ||
        scope == null ||
        fix == null ||
        _sending ||
        !fix.valid(now()) ||
        _acknowledgedAt == fix.capturedAt ||
        (live?.connected != true &&
            _sentAt != null &&
            now().difference(_sentAt!) < locationUpdateInterval)) {
      return;
    }
    _sending = true;
    try {
      var deliveredLive = false;
      if (live?.connected == true) {
        try {
          await live!.send(scope, fix);
          deliveredLive = true;
        } on LocationAccessDenied {
          rethrow;
        } catch (_) {
          // A lost acknowledgement can be retried safely: the API accepts only
          // newer timestamps. Keep only the latest fix, never a GPS backlog.
        }
      }
      if (_disposed || revision != _revision) return;
      if (!deliveredLive) {
        if (_sentAt != null &&
            now().difference(_sentAt!) < locationUpdateInterval) {
          return;
        }
        _sentAt = now();
        await send(scope, fix);
      }
      if (!_disposed && revision == _revision) {
        _acknowledgedAt = fix.capturedAt;
        lastSent = now();
        message = fix.mocked
            ? 'Localização simulada · ${deliveredLive ? 'em tempo real' : 'contingência HTTP'}'
            : 'Localização · ${deliveredLive ? 'em tempo real' : 'contingência HTTP'}';
      }
    } on LocationAccessDenied {
      if (!_disposed && revision == _revision) {
        suspend(
          'Turno ou acesso indisponível. Atualize o turno antes de ativar o GPS.',
        );
      }
    } catch (_) {
      if (!_disposed && revision == _revision) {
        message = 'Sem atualização do mapa. Nova tentativa em até 10s.';
      }
    } finally {
      _sending = false;
      if (!_disposed) notifyListeners();
      if (!_disposed &&
          active &&
          live?.connected == true &&
          _latest != null &&
          _latest!.capturedAt.isAfter(fix.capturedAt)) {
        unawaited(upload());
      }
    }
  }

  @override
  void dispose() {
    _disposed = true;
    _revision++;
    _timer?.cancel();
    unawaited(_subscription?.cancel());
    live?.removeListener(_liveChanged);
    live?.dispose();
    super.dispose();
  }
}
