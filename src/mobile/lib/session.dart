import 'package:flutter/foundation.dart';

import 'dart:math';
import 'dart:async';

import 'data/driver_api.dart';
import 'data/models.dart';
import 'data/route_models.dart';
import 'data/delivery_store.dart';
import 'location_tracker.dart';
import 'driver_notices.dart';

class DriverSession extends ChangeNotifier {
  DriverSession(
    this._gateway, {
    DeliveryStore? local,
    DateTime Function()? now,
    LocationSource? locations,
    LiveLocationChannel? liveLocations,
    this.notifications,
  }) : _local = local ?? const NoDeliveryStore(),
       _liveLocations = liveLocations,
       _now = now ?? DateTime.now {
    liveLocations?.onItineraryChanged = () {
      if (!_disposed) {
        itineraryRevision++;
        _queueNoticeRefresh();
        notifyListeners();
      }
    };
    liveLocations?.onDriverNotice = (notice) {
      if (!_disposed && !restoring && notifications?.receive(notice) == true) {
        _queueNoticeRefresh();
      }
    };
    notifications?.addListener(_noticeChanged);
    addListener(_locationScopeChanged);
    if (locations != null) {
      location = DriverLocationTracker(
        locations,
        send: _sendPosition,
        live: liveLocations,
        now: _now,
      );
      location!.addListener(_locationChanged);
    }
    _syncTimer = Timer.periodic(const Duration(seconds: 30), (_) {
      unawaited(checkConnection());
    });
  }
  final DriverGateway _gateway;
  final LiveLocationChannel? _liveLocations;
  final DriverNotices? notifications;
  Timer? _noticeRefreshTimer;
  TrackingScope? _noticeRefreshScope;
  void _noticeChanged() {
    if (!_disposed) notifyListeners();
  }

  void _queueNoticeRefresh() {
    if (_disposed || _locationScope == null) return;
    _noticeRefreshScope = _locationScope;
    _scheduleNoticeRefresh();
  }

  void _scheduleNoticeRefresh() {
    if (_disposed ||
        _noticeRefreshTimer != null ||
        _noticeRefreshScope == null ||
        busy ||
        syncing ||
        restoring ||
        commands.isNotEmpty) {
      return;
    }
    _noticeRefreshTimer = Timer(const Duration(milliseconds: 300), () {
      _noticeRefreshTimer = null;
      if (_disposed || _noticeRefreshScope != _locationScope) {
        _noticeRefreshScope = null;
        return;
      }
      if (busy || syncing || restoring || commands.isNotEmpty) return;
      _noticeRefreshScope = null;
      unawaited(refreshOperation());
    });
  }

  int itineraryRevision = 0;
  bool get itineraryLive => _liveLocations?.connected == true;
  Future<T> _inItineraryContext<T>(
    Future<T> Function(String company, String shift) work,
  ) async {
    final companyId = company?.id,
        branchId = branch?.id,
        shiftId = operation?.shift?.id,
        userId = person?.id,
        generation = _generation;
    if (_disposed ||
        !canOperate ||
        companyId == null ||
        branchId == null ||
        shiftId == null ||
        operation?.shift?.status != 'open') {
      throw const ApiFailure('O turno não está mais disponível.', status: 404);
    }
    final result = await work(companyId, shiftId);
    if (_disposed ||
        company?.id != companyId ||
        branch?.id != branchId ||
        person?.id != userId ||
        operation?.shift?.id != shiftId ||
        operation?.shift?.status != 'open') {
      throw const ApiFailure(
        'A operação mudou. Abra novamente o itinerário.',
        status: 404,
      );
    }
    if (generation != _generation) {
      throw const ApiFailure(
        'A operação foi atualizada. Atualize o itinerário.',
        retryable: true,
      );
    }
    return result;
  }

  Future<DriverItinerary> loadItinerary() => _inItineraryContext(
    (company, shift) => _gateway.loadItinerary(company, shift),
  );
  Future<DriverItinerary> reorderItinerary(String version, List<String> ids) =>
      _inItineraryContext(
        (company, shift) =>
            _gateway.reorderItinerary(company, shift, version, ids),
      );
  Future<DeliveryRoute> calculateItinerary() => _inItineraryContext(
    (company, shift) => _gateway.calculateItinerary(company, shift),
  );
  Future<DeliveryRoute> loadDeliveryRoute(
    String orderId,
    String dispatchId,
  ) async {
    final generation = _generation,
        companyId = company?.id,
        branchId = branch?.id,
        shiftId = operation?.shift?.id;
    if (_disposed ||
        !canOperate ||
        companyId == null ||
        branchId == null ||
        shiftId == null ||
        operation?.shift?.status != 'open' ||
        visibleOperation?.orders.any(
              (o) =>
                  o.id == orderId &&
                  o.dispatchId == dispatchId &&
                  o.dispatchStatus != 'delivered',
            ) !=
            true) {
      throw const ApiFailure(
        'Esta viagem não está mais disponível.',
        status: 404,
      );
    }
    final route = await _gateway.calculateRoute(companyId, orderId, dispatchId);
    if (_disposed ||
        company?.id != companyId ||
        branch?.id != branchId ||
        operation?.shift?.id != shiftId ||
        route.orderId != orderId ||
        route.shiftId != shiftId) {
      throw const ApiFailure(
        'A operação mudou. Abra novamente a rota.',
        status: 404,
      );
    }
    // A refresh also advances the request generation. Discard its older route
    // response without treating a still-valid trip as revoked.
    if (generation != _generation) {
      throw const ApiFailure(
        'Os dados da operação foram atualizados. Recalcule a rota.',
        retryable: true,
      );
    }
    return route;
  }

  DriverLocationTracker? location;
  DateTime? _lastLocationAcknowledgement;
  void _locationChanged() {
    if (_disposed) return;
    final acknowledged = location?.lastSent;
    if (acknowledged != null && acknowledged != _lastLocationAcknowledgement) {
      _lastLocationAcknowledgement = acknowledged;
      _connectionResult(true);
    }
    notifyListeners();
  }

  TrackingScope? get _locationScope =>
      person != null &&
          company != null &&
          branch != null &&
          canOperate &&
          operation?.shift != null &&
          operation!.shift!.status != 'closed'
      ? (
          userId: person!.id,
          companyId: company!.id,
          branchId: branch!.id,
          shiftId: operation!.shift!.id,
        )
      : null;
  void _locationScopeChanged() {
    location?.updateScope(_locationScope);
    if (!restoring) notifications?.updateScope(_locationScope);
    _scheduleNoticeRefresh();
  }

  Future<void> _sendPosition(TrackingScope scope, DriverFix fix) async {
    if (scope != _locationScope) throw StateError('Turno alterado.');
    final generation = _generation;
    try {
      await _gateway.reportPosition(scope.companyId, scope.shiftId, {
        'latitude': fix.latitude,
        'longitude': fix.longitude,
        'accuracy': fix.accuracy,
        'capturedAt': fix.capturedAt.toUtc().toIso8601String(),
        'isMocked': fix.mocked,
      });
      if (!_disposed && generation == _generation && scope == _locationScope) {
        _connectionResult(true);
      }
    } catch (failure) {
      if (!_disposed && generation == _generation && scope == _locationScope) {
        _communicationFailed(failure);
        if (failure is ApiFailure && [401, 403, 404].contains(failure.status)) {
          location?.suspend(
            'Turno ou acesso indisponível. Atualize o turno antes de ativar o GPS.',
          );
        }
      }
      rethrow;
    }
  }

  final DeliveryStore _local;
  final DateTime Function() _now;
  Timer? _syncTimer;
  Future<void> _localWrites = Future.value();
  Json? _cachedContext;
  final List<DeliveryCommand> commands = [];
  bool syncing = false, offline = false;
  bool _foreground = true, _checkingConnection = false;
  bool _checkAfterResume = false;
  int _connectionRevision = 0;
  DateTime? _lastCommunication;

  void _connectionResult(bool available) {
    _connectionRevision++;
    _lastCommunication = _now();
    offline = !available;
  }

  void _communicationFailed(Object failure) {
    if (failure is! ApiFailure) return;
    if (failure.isCommunicationFailure) {
      _connectionResult(false);
    } else if (failure.status != null) {
      // An authorization, validation or rate-limit response still proves contact.
      _connectionResult(true);
    }
  }

  void setForeground(bool foreground) {
    if (_disposed || _foreground == foreground) return;
    _foreground = foreground;
    location?.foreground = foreground;
    if (foreground && location != null && !location!.active) {
      unawaited(location!.start(requestPermission: false));
    }
    // Ignore a check started before the application was paused.
    _connectionRevision++;
    if (foreground) {
      if (_checkingConnection) {
        _checkAfterResume = true;
      } else {
        unawaited(checkConnection(force: true));
      }
    }
  }

  Future<void> checkConnection({bool force = false}) async {
    if (_disposed ||
        !_foreground ||
        person == null ||
        busy ||
        syncing ||
        completedLoading ||
        _checkingConnection) {
      return;
    }
    if (commands.isNotEmpty && commands.first.failure == null) {
      await syncDeliveries();
      return;
    }
    if (!force &&
        _lastCommunication != null &&
        _now().difference(_lastCommunication!) < const Duration(seconds: 25)) {
      return;
    }
    final generation = _generation, revision = _connectionRevision;
    _checkingConnection = true;
    try {
      await _gateway.checkConnection();
      if (!_disposed &&
          _foreground &&
          generation == _generation &&
          revision == _connectionRevision) {
        _connectionResult(true);
      }
    } catch (_) {
      if (!_disposed &&
          _foreground &&
          generation == _generation &&
          revision == _connectionRevision) {
        _connectionResult(false);
      }
    } finally {
      _checkingConnection = false;
      if (!_disposed) notifyListeners();
      if (!_disposed && _foreground && _checkAfterResume) {
        _checkAfterResume = false;
        unawaited(checkConnection(force: true));
      }
    }
  }

  String? syncError;
  bool hasPending(String? dispatchId) =>
      commands.any((c) => c.dispatchId == dispatchId);
  OperationAccess? get visibleOperation {
    var result = operation;
    if (result == null) return null;
    for (final c in commands.where(
      (c) =>
          c.companyId == company?.id &&
          c.branchId == branch?.id &&
          c.shiftId == result!.shift?.id,
    )) {
      result = projectDelivery(result!, c);
    }
    return result;
  }

  bool _disposed = false, _historyBusy = false;
  int _historyRequest = 0;
  String? _historyShift, _historyError;
  bool get completedLoading =>
      _historyShift == operation?.shift?.id && _historyBusy;
  String? get completedError =>
      _historyShift == operation?.shift?.id ? _historyError : null;

  OperationAccess _keepCompleted(
    OperationAccess fresh,
    OperationAccess? previous,
  ) {
    if (fresh.shift == null || fresh.shift?.id != previous?.shift?.id) {
      return fresh;
    }
    final ids = fresh.orders.map((o) => o.dispatchId).toSet();
    return fresh.withOrders(
      [
        ...fresh.orders,
        ...previous!.orders.where(
          (o) => o.dispatchStatus == 'delivered' && !ids.contains(o.dispatchId),
        ),
      ],
      completedTotal: previous.completedTotal,
      completedPage: previous.completedPage,
    );
  }

  Future<void> loadCompletedOrders({int page = 1}) async {
    final shift = operation?.shift;
    if (busy ||
        syncing ||
        completedLoading ||
        shift == null ||
        company == null ||
        branch == null ||
        !canOperate ||
        page < 1) {
      return;
    }
    final generation = _generation, request = ++_historyRequest;
    final companyId = company!.id, branchId = branch!.id;
    _historyShift = shift.id;
    _historyError = null;
    _historyBusy = true;
    notifyListeners();
    try {
      if (commands.isNotEmpty) {
        throw const ApiFailure(
          'Sincronize os registros antes de atualizar os concluídos.',
        );
      }
      final result = await _gateway.loadCompletedOrders(
        companyId,
        shift.id,
        page: page,
      );
      if (generation != _generation ||
          request != _historyRequest ||
          company?.id != companyId ||
          branch?.id != branchId ||
          operation?.shift?.id != shift.id) {
        return;
      }
      operation = operation!.withOrders(
        [
          ...operation!.orders.where((o) => o.dispatchStatus != 'delivered'),
          ...result.items,
        ],
        completedTotal: result.total,
        completedPage: result.page,
      );
      _connectionResult(true);
      await _persistLocal();
    } catch (failure) {
      if (generation == _generation && request == _historyRequest) {
        _communicationFailed(failure);
        _historyError = _message(failure);
      }
    } finally {
      if (request == _historyRequest) {
        _historyBusy = false;
        if (!_disposed) notifyListeners();
      }
    }
  }

  Person? person;
  Company? company;
  CompanyAccess? access;
  Branch? branch;
  OperationAccess? operation;
  ({String id, String branch, String vehicle})? _openAttempt;
  bool get canOperate =>
      access?.scope.permissions.contains('shifts.operate') == true;
  bool busy = false;
  bool restoring = false;
  bool removalFailed = false;
  String? get rememberedPhone => _gateway.rememberedPhone;
  bool get hasRememberedSession => _gateway.hasRememberedSession;
  String? error;
  int _generation = 0;

  Future<void> restoreSavedAccess() async {
    if (busy) return;
    final generation = ++_generation;
    restoring = true;
    busy = true;
    error = null;
    notifyListeners();
    try {
      final result = await _gateway.restoreSession();
      if (generation == _generation) {
        person = result;
        if (result != null) _connectionResult(true);
        if (result != null) await _restoreLocal(result, generation);
      }
    } catch (failure) {
      if (generation == _generation) {
        _communicationFailed(failure);
        if (failure is ApiFailure &&
            failure.retryable &&
            _gateway.hasRememberedSession &&
            _gateway.sessionUserId != null &&
            person == null) {
          try {
            final cached = await _local.read(_gateway.sessionUserId!);
            if (generation == _generation && cached?['context'] != null) {
              final cachedPerson = Person.fromJson(
                (cached!['context'] as Json)['person'] as Json,
              );
              if (cachedPerson.id != _gateway.sessionUserId) {
                throw const FormatException('Account mismatch');
              }
              person = cachedPerson;
              await _restoreLocal(
                cachedPerson,
                generation,
                cached: cached,
                connected: false,
              );
            }
          } catch (_) {
            if (generation == _generation) error = 'Não foi possível recuperar a operação salva. Conecte-se à central para entrar.';
          }
        }
        if (person == null) error ??= _message(failure);
      }
    } finally {
      if (generation == _generation) {
        restoring = false;
        busy = false;
        notifyListeners();
        if (person != null && commands.isNotEmpty) unawaited(syncDeliveries());
      }
    }
  }

  Future<void> signIn(
    String phone,
    String password, {
    bool remember = false,
  }) async {
    if (busy) return;
    final generation = ++_generation;
    busy = true;
    error = null;
    notifyListeners();
    try {
      final result = await _gateway.signIn(phone, password, remember: remember);
      if (generation == _generation) {
        person = result;
        _connectionResult(true);
        await _restoreLocal(result, generation);
      }
    } catch (failure) {
      if (generation == _generation) {
        _communicationFailed(failure);
        error = _message(failure);
      }
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
        if (commands.isNotEmpty) unawaited(syncDeliveries());
      }
    }
  }

  Future<void> selectCompany(Company selected) async {
    if (commands.isNotEmpty && company?.id != selected.id) {
      error = 'Sincronize os registros pendentes antes de trocar de empresa.';
      notifyListeners();
      return;
    }
    if (busy ||
        syncing ||
        person == null ||
        !person!.companies.any((c) => c.id == selected.id)) {
      return;
    }
    final generation = ++_generation;
    company = null;
    branch = null;
    access = null;
    operation = null;
    _openAttempt = null;
    error = null;
    busy = true;
    notifyListeners();
    try {
      final result = await _gateway.loadCompany(selected.id);
      if (generation == _generation) {
        _connectionResult(true);
        company = selected;
        access = result;
      }
    } catch (failure) {
      if (generation == _generation) {
        _communicationFailed(failure);
        if (failure is ApiFailure && failure.status == 401) {
          await signOut();
          error = failure.message;
          notifyListeners();
        } else {
          error = _message(failure);
        }
      }
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
  }

  Future<void> selectBranch(Branch selected) async {
    if (busy ||
        syncing ||
        access == null ||
        !access!.branches.any((b) => b.id == selected.id)) {
      return;
    }
    branch = selected;
    operation = null;
    error = null;
    notifyListeners();
    if (canOperate) await refreshOperation();
  }

  Future<void> refreshOperation({int ordersPage = 1}) async {
    if (syncing) return;
    if (commands.isNotEmpty) {
      await syncDeliveries(retry: true);
      return;
    }
    if (busy || company == null || branch == null || !canOperate) return;
    final companyId = company!.id;
    final branchId = branch!.id;
    await _operate(() async {
      final result = await _gateway.loadOperation(
        companyId,
        branchId,
        ordersPage: ordersPage,
      );
      return result;
    });
  }

  // The itinerary includes every active trip, while the order list is paginated.
  // Resolve a card outside the loaded page through the existing authorised reads.
  Future<bool> prepareDeliveryRoute(String orderId, String dispatchId) async {
    bool containsTrip(OperationAccess? value) =>
        value?.orders.any(
          (o) =>
              o.id == orderId &&
              o.dispatchId == dispatchId &&
              ['assigned', 'in_delivery'].contains(o.dispatchStatus),
        ) ==
        true;
    final companyId = company?.id,
        branchId = branch?.id,
        shiftId = operation?.shift?.id,
        userId = person?.id;
    if (_disposed ||
        !canOperate ||
        companyId == null ||
        branchId == null ||
        shiftId == null ||
        operation?.shift?.status != 'open') {
      return false;
    }
    if (containsTrip(visibleOperation)) return true;
    if (busy || syncing || commands.isNotEmpty || offline) {
      error =
          'Conecte-se e sincronize os registros para carregar esta entrega.';
      notifyListeners();
      return false;
    }
    await _operate(() async {
      final generation = _generation;
      for (var page = 1; ; page++) {
        final fresh = await _gateway.loadOperation(
          companyId,
          branchId,
          ordersPage: page,
        );
        if (_disposed ||
            generation != _generation ||
            person?.id != userId ||
            company?.id != companyId ||
            branch?.id != branchId ||
            operation?.shift?.id != shiftId ||
            fresh.shift?.id != shiftId ||
            fresh.active?.companyId != companyId ||
            fresh.shift?.branchId != branchId ||
            fresh.shift?.status != 'open') {
          throw const ApiFailure(
            'A operação mudou. Abra novamente o itinerário.',
            status: 404,
          );
        }
        if (containsTrip(fresh)) return fresh;
        if (fresh.orders.isEmpty || page * 20 >= fresh.ordersTotal) break;
      }
      throw const ApiFailure(
        'Esta viagem não está mais disponível. Atualize o itinerário.',
        status: 404,
      );
    });
    return !_disposed &&
        person?.id == userId &&
        company?.id == companyId &&
        branch?.id == branchId &&
        operation?.shift?.id == shiftId &&
        containsTrip(visibleOperation);
  }

  Future<void> openShift(ShiftVehicle vehicle) async {
    if (commands.isNotEmpty) return;
    if (busy ||
        !canOperate ||
        operation == null ||
        operation!.active != null ||
        !operation!.vehicles.any((v) => v.id == vehicle.id) ||
        branch == null ||
        company == null) {
      return;
    }
    final branchId = branch!.id, companyId = company!.id;
    if (_openAttempt?.branch != branchId ||
        _openAttempt?.vehicle != vehicle.id) {
      final bytes = List<int>.generate(16, (_) => Random.secure().nextInt(256));
      bytes[6] = (bytes[6] & 15) | 64;
      bytes[8] = (bytes[8] & 63) | 128;
      final hex = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
      _openAttempt = (
        id: '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}',
        branch: branchId,
        vehicle: vehicle.id,
      );
    }
    final attemptId = _openAttempt!.id;
    await _operate(() async {
      final result = await _gateway.openShift(
        companyId,
        branchId,
        vehicle.id,
        attemptId,
      );
      return OperationAccess(
        result.status == 'closed'
            ? null
            : ActiveShift(result.id, companyId, result.branchId),
        result.status == 'closed' ? null : result,
        [],
      );
    });
  }

  Future<void> requestClose() async {
    if (commands.isNotEmpty) {
      error =
          'Sincronize as entregas antes de solicitar o fechamento do turno.';
      notifyListeners();
      return;
    }
    final shift = operation?.shift;
    if (busy ||
        !canOperate ||
        shift == null ||
        shift.status != 'open' ||
        company == null) {
      return;
    }
    final companyId = company!.id;
    await _operate(() async {
      final result = await _gateway.requestClose(companyId, shift);
      return OperationAccess(
        result.status == 'closed'
            ? null
            : ActiveShift(result.id, companyId, result.branchId),
        result.status == 'closed' ? null : result,
        [],
        cargo: operation?.cargo ?? [],
        orders: operation?.orders ?? [],
        ordersTotal: operation?.ordersTotal ?? 0,
        ordersPage: operation?.ordersPage ?? 1,
        activeOrdersOnly: operation?.activeOrdersOnly ?? false,
        completedTotal: operation?.completedTotal,
        completedPage: operation?.completedPage ?? 1,
      );
    });
  }

  Future<void> _operate(Future<OperationAccess> Function() action) async {
    if (busy || syncing) return;
    final generation = ++_generation;
    busy = true;
    error = null;
    notifyListeners();
    try {
      final result = await action();
      if (generation == _generation) {
        operation = _keepCompleted(result, operation);
        _connectionResult(true);
        _openAttempt = null;
        await _persistLocal();
      }
    } catch (failure) {
      if (generation == _generation) {
        _communicationFailed(failure);
        if (failure is ApiFailure && failure.status == 401) {
          await signOut();
        }
        error = _message(failure);
        notifyListeners();
      }
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
  }

  void changeCompany() {
    if (commands.isNotEmpty) {
      error = 'Sincronize os registros pendentes antes de trocar de empresa.';
      notifyListeners();
      return;
    }
    _generation++;
    company = null;
    access = null;
    branch = null;
    operation = null;
    _openAttempt = null;
    syncing = false;
    busy = false;
    error = null;
    notifyListeners();
  }

  void changeBranch() {
    if (commands.isNotEmpty) {
      error = 'Sincronize os registros pendentes antes de trocar de filial.';
      notifyListeners();
      return;
    }
    _generation++;
    branch = null;
    operation = null;
    _openAttempt = null;
    commands.clear();
    _cachedContext = null;
    syncing = false;
    syncError = null;
    busy = false;
    error = null;
    notifyListeners();
  }

  Future<void> signOut() async {
    final generation = ++_generation;
    final cleared = _gateway.forgetSession();
    commands.clear();
    _cachedContext = null;
    syncing = false;
    _lastCommunication = null;
    _checkAfterResume = false;
    _connectionRevision++;
    offline = false;
    syncError = null;
    person = null;
    company = null;
    access = null;
    branch = null;
    operation = null;
    _openAttempt = null;
    restoring = false;
    removalFailed = false;
    busy = true;
    error = null;
    notifyListeners();
    try {
      await cleared;
    } catch (_) {
      if (generation == _generation) {
        removalFailed = true;
        error = 'Não foi possível remover o acesso salvo deste aparelho. Tente novamente.';
      }
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
  }

  Future<void> _restoreLocal(
    Person current,
    int generation, {
    Json? cached,
    bool connected = true,
  }) async {
    final state = cached ?? await _local.read(current.id);
    if (generation != _generation || state == null) return;
    if (state['userId'] != current.id || state['version'] != 1) {
      throw const FormatException('Account mismatch');
    }
    commands.clear();
    commands.addAll(
      (state['commands'] as List).cast<Json>().map(DeliveryCommand.fromJson),
    );
    final context = state['context'] as Json?;
    _cachedContext = context;
    if (context == null) return;
    final selected = current.companies
        .where((c) => c.id == context['company'])
        .firstOrNull;
    if (selected == null) {
      syncError = commands.isEmpty ? null : 'O acesso à empresa foi revogado. Os registros estão preservados; fale com a central.';
      return;
    }
    CompanyAccess scope;
    try {
      scope = connected
          ? await _gateway.loadCompany(selected.id)
          : readAccess(context['access'] as Json);
    } on ApiFailure catch (failure) {
      if (generation != _generation) return;
      _communicationFailed(failure);
      if (!failure.retryable) {
        syncError = _message(failure);
        return;
      }
      connected = false;
      scope = readAccess(context['access'] as Json);
    }
    if (generation != _generation) return;
    final selectedBranch = scope.branches
        .where((b) => b.id == context['branch'])
        .firstOrNull;
    if (selectedBranch == null ||
        !scope.scope.permissions.contains('shifts.operate')) {
      syncError = 'O acesso à operação mudou. Fale com a central sobre os registros pendentes.';
      return;
    }
    final savedOperation = readOperation(context['operation'] as Json);
    if (savedOperation.shift == null ||
        savedOperation.active?.companyId != selected.id ||
        savedOperation.shift!.branchId != selectedBranch.id) {
      return;
    }
    var loaded = savedOperation;
    if (connected && commands.isEmpty) {
      try {
        loaded = _keepCompleted(
          await _gateway.loadOperation(
            selected.id,
            selectedBranch.id,
            ordersPage: savedOperation.ordersPage,
          ),
          savedOperation,
        );
      } on ApiFailure catch (failure) {
        if (generation != _generation) return;
        _communicationFailed(failure);
        if (!failure.retryable) {
          syncError = _message(failure);
          return;
        }
        connected = false;
      }
    }
    if (generation != _generation) return;
    company = selected;
    access = scope;
    branch = selectedBranch;
    operation = loaded;
    _connectionResult(connected);
    syncError = commands.where((c) => c.failure != null).firstOrNull?.failure;
  }

  Future<void> _persistLocal() {
    final current = person;
    if (current == null) return Future.value();
    if (operation != null && operation!.shift == null && commands.isEmpty) {
      _cachedContext = null;
    }
    if (company != null &&
        branch != null &&
        access != null &&
        operation?.shift != null) {
      _cachedContext = {
        'person': cachePerson(current),
        'company': company!.id,
        'branch': branch!.id,
        'access': cacheAccess(access!),
        'operation': cacheOperation(operation!),
      };
    }
    final state = <String, dynamic>{
      'version': 1,
      'userId': current.id,
      'context': _cachedContext,
      'commands': commands.map((c) => c.toJson()).toList(),
    };
    final write = _localWrites.then((_) => _local.write(current.id, state));
    _localWrites = write.then<void>(
      (_) {},
      onError: (Object _, StackTrace _) {},
    );
    return write;
  }

  static String operationId() {
    final bytes = List<int>.generate(16, (_) => Random.secure().nextInt(256));
    bytes[6] = (bytes[6] & 15) | 64;
    bytes[8] = (bytes[8] & 63) | 128;
    final h = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
    return '${h.substring(0, 8)}-${h.substring(8, 12)}-${h.substring(12, 16)}-${h.substring(16, 20)}-${h.substring(20)}';
  }

  String? deliveryBlocker(DriverOrder order) {
    final shown = visibleOperation;
    if (busy) return 'Aguarde a operação em andamento.';
    if (person == null ||
        company == null ||
        branch == null ||
        shown?.shift == null ||
        !canOperate) {
      return 'O acesso a esta operação não está disponível. Confira com a central.';
    }
    final current = shown!.orders
        .where((o) => o.id == order.id && o.dispatchId == order.dispatchId)
        .firstOrNull;
    if (current == null ||
        current.dispatchId == null ||
        current.dispatchVersion != order.dispatchVersion) {
      return 'Os dados desta viagem mudaram. Atualize os pedidos antes de continuar.';
    }
    if (!['assigned', 'in_delivery'].contains(current.dispatchStatus)) {
      return 'Esta viagem não está disponível para registrar uma entrega.';
    }
    if (current.dispatchStatus == 'assigned' && shown.shift!.status != 'open') {
      return 'O turno precisa estar aberto para iniciar a entrega. Confira com a central.';
    }
    if (commands.any((c) => c.failure != null)) {
      return 'Há um registro pendente de conferência. Toque em Sincronizar Registros; se a falha continuar, fale com a central.';
    }
    return null;
  }

  String? deliveryActionBlocker(DriverOrder order) {
    final blocker = deliveryBlocker(order);
    if (blocker != null) return blocker;
    final current = visibleOperation!.orders.firstWhere(
      (item) => item.id == order.id && item.dispatchId == order.dispatchId,
    );
    if (current.dispatchStatus == 'in_delivery' && current.hasPendingCargo) {
      return 'Carregue os itens pendentes e atualize a carga para liberar a confirmação da entrega.';
    }
    return null;
  }

  Map<String, ({int full, int empty})> deliveryCapacity(DriverOrder order) {
    final result = <String, ({int full, int empty})>{};
    for (final line in order.lines) {
      final previous = result[line.productId] ?? (full: 0, empty: 0);
      result[line.productId] = (
        full:
            previous.full +
            (line.mode == 'empty_container' ? 0 : line.quantity),
        empty:
            previous.empty +
            (line.mode == 'empty_container' ? line.quantity : 0),
      );
    }
    for (final id in result.keys.toList()) {
      final balance = visibleOperation?.cargo
          .where((c) => c.productId == id)
          .firstOrNull;
      final demand = result[id]!;
      final name = order.lines.firstWhere((i) => i.productId == id).name;
      final missing = order.pendingCargo.where(
        (p) =>
            p.productId == id || (p.productId == null && p.productName == name),
      );
      result[id] = (
        full: (demand.full - missing.fold<int>(0, (s, p) => s + p.full)).clamp(
          0,
          balance?.full ?? 0,
        ),
        empty: (demand.empty - missing.fold<int>(0, (s, p) => s + p.empty))
            .clamp(0, balance?.empty ?? 0),
      );
    }
    return result;
  }

  bool hasCargoForDelivery(DriverOrder order, List<Json> items) {
    final capacity = deliveryCapacity(order);
    for (final entry in capacity.entries) {
      var full = 0, empty = 0;
      for (final line in order.lines.where((l) => l.productId == entry.key)) {
        final item = items
            .where((i) => i['orderItemId'] == line.id)
            .firstOrNull;
        final q = item?['deliveredQuantity'];
        if (q is! int || q < 0) return false;
        if (line.mode == 'empty_container') {
          empty += q;
        } else {
          full += q;
        }
      }
      if (full > entry.value.full || empty > entry.value.empty) return false;
    }
    return true;
  }

  Future<bool> recordDelivery(
    DriverOrder order, {
    List<Json>? items,
    int paidCents = 0,
    String paymentMethod = 'unspecified',
    List<Json> containerReturns = const [],
  }) async {
    final shown = visibleOperation;
    final blocker = deliveryBlocker(order);
    if (blocker != null) {
      error = blocker;
      notifyListeners();
      return false;
    }
    final current = shown!.orders
        .where((o) => o.dispatchId == order.dispatchId)
        .firstOrNull;
    final completing = items != null;
    if (current == null ||
        current.dispatchId == null ||
        current.dispatchVersion != order.dispatchVersion ||
        current.dispatchStatus != (completing ? 'in_delivery' : 'assigned')) {
      return false;
    }
    if (completing) {
      if (containerReturns.length > 50 ||
          containerReturns.map((r) => r['productId']).toSet().length !=
              containerReturns.length ||
          containerReturns.any(
            (r) =>
                r['productId'] is! String ||
                r['quantity'] is! int ||
                (r['quantity'] as int) <= 0 ||
                !current.lines.any(
                  (i) => i.productId == r['productId'] && i.mode != 'unit',
                ) ||
                (r['quantity'] as int) >
                    (current.containerReturnBalances[r['productId']] ?? 0),
          )) {
        error = 'A devolução excede o saldo pendente deste cliente e produto. Atualize os dados.';
        notifyListeners();
        return false;
      }
      if (!hasCargoForDelivery(current, items)) {
        error = 'Informe somente as quantidades disponíveis na sua carga. O restante continuará pendente para a próxima viagem.';
        notifyListeners();
        return false;
      }
      if (items.length != current.lines.length ||
          items.map((i) => i['orderItemId']).toSet().length != items.length) {
        return false;
      }
      var total = 0;
      for (final line in current.lines) {
        final i = items.where((i) => i['orderItemId'] == line.id).firstOrNull;
        if (i == null ||
            i['deliveredQuantity'] is! int ||
            i['collectedQuantity'] is! int) {
          return false;
        }
        final q = i['deliveredQuantity'] as int,
            c = i['collectedQuantity'] as int;
        if (q < 0 ||
            q > line.quantity ||
            c < 0 ||
            c > q ||
            (line.mode != 'exchange' && c != 0) ||
            (line.mode == 'exchange' && q - c > current.deferredLimit(line))) {
          return false;
        }
        total += q * line.unitCents;
      }
      if (total <= 0 ||
          paidCents < 0 ||
          paidCents > total ||
          (paidCents < total && !current.allowPayLater) ||
          (paidCents > 0 && !['cash', 'card', 'pix'].contains(paymentMethod))) {
        return false;
      }
    }
    final generation = _generation;
    final command = DeliveryCommand(
      company!.id,
      branch!.id,
      shown.shift!.id,
      current.id,
      current.dispatchId!,
      completing ? 'complete' : 'start',
      {
        'operationId': operationId(),
        'expectedVersion': current.dispatchVersion,
        'occurredAt': DateTime.now().toUtc().toIso8601String(),
        if (completing) ...{
          'items': items,
          'paidAmount': paidCents / 100,
          'paymentMethod': paymentMethod,
          if (containerReturns.isNotEmpty) 'containerReturns': containerReturns,
        },
      },
    );
    busy = true;
    error = null;
    commands.add(command);
    notifyListeners();
    try {
      await _persistLocal();
    } catch (_) {
      commands.remove(command);
      if (generation == _generation) {
        error = 'Não foi possível salvar no aparelho. A entrega não foi registrada. Tente novamente.';
      }
      return false;
    } finally {
      if (generation == _generation) {
        busy = false;
        notifyListeners();
      }
    }
    if (generation != _generation) return false;
    unawaited(syncDeliveries());
    return true;
  }

  Future<void> syncDeliveries({bool retry = false}) async {
    if (_disposed ||
        !_foreground ||
        syncing ||
        busy ||
        person == null ||
        company == null ||
        branch == null ||
        operation?.shift == null ||
        commands.isEmpty) {
      return;
    }
    if (!retry && commands.first.failure != null) return;
    final generation = _generation;
    syncing = true;
    syncError = null;
    notifyListeners();
    try {
      while (_foreground && commands.isNotEmpty && generation == _generation) {
        final command = commands.first;
        if (command.companyId != company!.id ||
            command.branchId != branch!.id ||
            command.shiftId != operation!.shift!.id) {
          syncError = 'Existe um registro de outra operação aguardando conferência. Fale com a central.';
          break;
        }
        try {
          final receipt = await _gateway.sendDelivery(
            command.companyId,
            command.orderId,
            command.dispatchId,
            command.kind,
            command.body,
          );
          if (receipt['dispatchId'] != command.dispatchId) {
            throw const ApiFailure(
              'A central retornou outra viagem. O registro permanece salvo para conferência.',
              status: 409,
            );
          }
          if (generation != _generation) return;
          _connectionResult(true);
          final previous = operation!;
          operation = projectDelivery(previous, command, receipt: receipt);
          commands.removeAt(0);
          try {
            await _persistLocal();
          } catch (_) {
            if (generation == _generation) {
              operation = previous;
              commands.insert(0, command);
            }
            rethrow;
          }
        } catch (failure) {
          if (generation != _generation) return;
          syncError = _message(failure);
          _communicationFailed(failure);
          if (failure is! ApiFailure ||
              (!failure.retryable && !failure.isCommunicationFailure)) {
            command.failure = syncError;
            await _persistLocal();
          }
          break;
        }
      }
      if (_foreground && commands.isEmpty && generation == _generation) {
        try {
          final updated = await _gateway.loadOperation(
            company!.id,
            branch!.id,
            ordersPage: operation!.ordersPage,
          );
          if (generation == _generation) {
            operation = _keepCompleted(updated, operation);
            _connectionResult(true);
            await _persistLocal();
          }
        } on ApiFailure catch (failure) {
          if (generation == _generation) {
            _communicationFailed(failure);
            syncError = _message(failure);
          }
        }
      }
    } catch (_) {
      if (generation == _generation) syncError = 'O registro permanece salvo. Não foi possível atualizar a sincronização neste momento.';
    } finally {
      if (generation == _generation) {
        syncing = false;
        notifyListeners();
      }
    }
  }

  String _message(Object failure) => failure is ApiFailure
      ? failure.message
      : 'Não foi possível conectar à central. Tente novamente.';
  @override
  void dispose() {
    _disposed = true;
    _liveLocations?.onItineraryChanged = null;
    _liveLocations?.onDriverNotice = null;
    _noticeRefreshTimer?.cancel();
    notifications?.removeListener(_noticeChanged);
    notifications?.dispose();
    location?.removeListener(_locationChanged);
    location?.dispose();
    _syncTimer?.cancel();
    _generation++;
    _gateway.clearSession();
    super.dispose();
  }
}
