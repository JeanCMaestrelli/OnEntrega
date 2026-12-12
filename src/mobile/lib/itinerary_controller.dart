import 'dart:async';
import 'dart:math';

import 'package:flutter/foundation.dart';

import 'data/driver_api.dart';
import 'data/route_models.dart';
import 'location_tracker.dart';
import 'session.dart';

class ItineraryController extends ChangeNotifier {
  ItineraryController(this.session, {DateTime Function()? now})
    : now = now ?? DateTime.now {
    _scope = contextKey;
    _revision = session.itineraryRevision;
    _operation = session.operation;
    session.addListener(_changed);
    _timer = Timer.periodic(const Duration(seconds: 10), (_) => _tick());
    scheduleMicrotask(refresh);
  }
  final DriverSession session;
  final DateTime Function() now;
  late final Object _scope;
  Object? _operation;
  late int _revision;
  int _generation = 0;
  bool _disposed = false,
      _foreground = true,
      _refreshQueued = false,
      _automatic = true,
      _denied = false;
  Timer? _timer;
  DateTime? _attemptedAt;
  DriverItinerary? plan;
  List<ItineraryStop> stops = [];
  DeliveryRoute? route;
  bool loading = false,
      saving = false,
      calculating = false,
      changedElsewhere = false;
  String? error;
  Object get contextKey => (
    session.person?.id,
    session.company?.id,
    session.branch?.id,
    session.operation?.shift?.id,
  );
  bool get available =>
      !_disposed &&
      !_denied &&
      contextKey == _scope &&
      session.canOperate &&
      session.operation?.shift?.status == 'open';
  bool get dirty =>
      plan != null &&
      !listEquals(
        stops.map((s) => s.dispatchId).toList(),
        plan!.stops.map((s) => s.dispatchId).toList(),
      );
  bool get canEdit =>
      available &&
      plan?.canEdit == true &&
      !session.offline &&
      session.commands.isEmpty;
  DriverFix? get fix => available ? session.location?.latest : null;
  String get vehicleType => session.operation?.shift?.vehicleType ?? 'other';
  ItineraryStop? get next => available && stops.isNotEmpty ? stops.first : null;
  String? get blocker => !available
      ? 'Este turno não está mais disponível.'
      : session.commands.isNotEmpty
      ? 'Sincronize as entregas pendentes antes de atualizar o itinerário.'
      : session.offline
      ? 'Sem conexão. Exibindo a última sequência carregada.'
      : plan == null
      ? 'Carregue o itinerário para continuar.'
      : stops.isEmpty
      ? 'Nenhuma entrega ativa neste turno.'
      : dirty
      ? 'Salve a nova ordem antes de calcular o percurso.'
      : changedElsewhere
      ? 'O itinerário foi atualizado. Atualize as paradas antes de continuar.'
      : stops.length > 50
      ? 'O cálculo do percurso aceita até 50 paradas.'
      : stops.any((s) => s.destination == null)
      ? 'A central precisa marcar o destino de todas as paradas.'
      : fix == null
      ? 'Ative o GPS e aguarde uma localização recente.'
      : session.location?.lastSent == null
      ? 'Enviando a primeira localização para a central…'
      : null;
  void _clearRoute() {
    _generation++;
    calculating = false;
    route = null;
  }

  void _changed() {
    if (_disposed) return;
    if (!available) {
      _generation++;
      plan = null;
      stops = [];
      route = null;
      loading = false;
      saving = false;
      calculating = false;
      notifyListeners();
      return;
    }
    if (_revision != session.itineraryRevision ||
        !identical(_operation, session.operation)) {
      _revision = session.itineraryRevision;
      _operation = session.operation;
      unawaited(refresh());
    }
    notifyListeners();
    _maybeCalculate();
  }

  void setForeground(bool foreground) {
    _foreground = foreground;
    if (foreground) {
      unawaited(refresh());
    }
  }

  Future<void> refresh({bool discard = false}) async {
    if (!available || !_foreground) return;
    if (loading || saving) {
      _refreshQueued = true;
      return;
    }
    if (dirty && !discard) {
      changedElsewhere = true;
      _automatic = false;
      _clearRoute();
      notifyListeners();
      return;
    }
    final generation = _generation;
    loading = true;
    error = null;
    notifyListeners();
    try {
      final fresh = await session.loadItinerary();
      if (!available || generation != _generation) return;
      if (fresh.shiftId != session.operation?.shift?.id) {
        throw const ApiFailure('Turno inválido.', status: 404);
      }
      if (plan?.version != fresh.version || discard) {
        _clearRoute();
        stops = [...fresh.stops];
        _attemptedAt = null;
      } else {
        stops = stops
            .map(
              (s) =>
                  fresh.stops.firstWhere((n) => n.dispatchId == s.dispatchId),
            )
            .toList();
      }
      plan = fresh;
      changedElsewhere = false;
    } catch (failure) {
      if (!_disposed && generation == _generation) _failure(failure);
    } finally {
      if (!_disposed) {
        loading = false;
        notifyListeners();
        if (_refreshQueued && available) {
          _refreshQueued = false;
          scheduleMicrotask(refresh);
        } else {
          _maybeCalculate();
        }
      }
    }
  }

  void move(int index, int delta) {
    final target = index + delta;
    if (!canEdit ||
        saving ||
        index < 0 ||
        index >= stops.length ||
        target < 0 ||
        target >= stops.length) {
      return;
    }
    final draft = [...stops], item = stops[index];
    draft[index] = draft[target];
    draft[target] = item;
    stops = draft;
    _automatic = false;
    _clearRoute();
    error = null;
    notifyListeners();
  }

  Future<void> save() async {
    if (!canEdit || !dirty || saving || changedElsewhere) return;
    saving = true;
    error = null;
    final generation = _generation;
    notifyListeners();
    try {
      final fresh = await session.reorderItinerary(
        plan!.version,
        stops.map((s) => s.dispatchId).toList(),
      );
      if (!available || generation != _generation) return;
      _clearRoute();
      plan = fresh;
      stops = [...fresh.stops];
      changedElsewhere = false;
      _automatic = true;
      _attemptedAt = null;
    } catch (failure) {
      if (!_disposed && generation == _generation) {
        _failure(failure);
        if (failure is ApiFailure && failure.status == 409) {
          changedElsewhere = true;
        }
      }
    } finally {
      if (!_disposed) {
        saving = false;
        notifyListeners();
        if (_refreshQueued && available) {
          _refreshQueued = false;
          unawaited(refresh());
        } else {
          _maybeCalculate();
        }
      }
    }
  }

  Future<void> calculate() async {
    if (!available ||
        !_foreground ||
        blocker != null ||
        loading ||
        saving ||
        calculating) {
      return;
    }
    calculating = true;
    error = null;
    _automatic = true;
    _attemptedAt = now();
    final generation = ++_generation, version = plan!.version;
    notifyListeners();
    try {
      final result = await session.calculateItinerary();
      if (!available || generation != _generation) return;
      if (result.itineraryVersion != version ||
          !listEquals(
            result.stops.map((s) => s.dispatchId).toList(),
            stops.map((s) => s.dispatchId).toList(),
          )) {
        _clearRoute();
        await refresh(discard: true);
        return;
      }
      route = result;
    } catch (failure) {
      if (!_disposed && generation == _generation) {
        _automatic = false;
        _failure(failure);
        if (failure is ApiFailure && failure.status == 409) {
          _clearRoute();
          unawaited(refresh());
        }
      }
    } finally {
      if (!_disposed && generation == _generation) {
        calculating = false;
        notifyListeners();
      }
    }
  }

  void _failure(Object failure) {
    if (failure is ApiFailure && [401, 403, 404].contains(failure.status)) {
      _denied = true;
      plan = null;
      stops = [];
      route = null;
    }
    error = failure is ApiFailure
        ? failure.message
        : 'Não foi possível atualizar o itinerário. Tente novamente.';
  }

  void _tick() {
    if (!available || !_foreground) return;
    if (!session.itineraryLive && !session.offline && !dirty) {
      unawaited(refresh());
    }
    _maybeCalculate();
  }

  void _maybeCalculate() {
    if (!available || !_foreground) return;
    if (!_automatic ||
        blocker != null ||
        calculating ||
        loading ||
        saving ||
        _attemptedAt != null &&
            now().difference(_attemptedAt!) < const Duration(seconds: 30)) {
      return;
    }
    final origin = route?.origin, current = fix;
    if (origin == null || current == null) {
      unawaited(calculate());
      return;
    }
    final meters = sqrt(
      pow((origin.latitude - current.latitude) * 111320, 2) +
          pow(
            (origin.longitude - current.longitude) *
                111320 *
                cos(origin.latitude * pi / 180),
            2,
          ),
    );
    if (meters >= 100) unawaited(calculate());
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
