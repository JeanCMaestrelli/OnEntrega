import 'dart:async';
import 'dart:io';

import 'json_transport.dart';
import 'models.dart';
import 'route_models.dart';
import 'session_store.dart';

class ApiFailure implements Exception {
  const ApiFailure(
    this.message, {
    this.status,
    this.retryable = false,
    this.unavailable = false,
  });
  final String message;
  final int? status;
  final bool retryable;
  final bool unavailable;
  bool get isCommunicationFailure =>
      unavailable || (status == null ? retryable : status! >= 500);
  @override
  String toString() => message;
}

abstract interface class DriverGateway {
  Future<DriverItinerary> loadItinerary(String companyId, String shiftId);
  Future<DriverItinerary> reorderItinerary(
    String companyId,
    String shiftId,
    String version,
    List<String> dispatchIds,
  );
  Future<DeliveryRoute> calculateItinerary(String companyId, String shiftId);
  Future<DeliveryRoute> calculateRoute(
    String companyId,
    String orderId,
    String dispatchId,
  );
  Future<void> reportPosition(String companyId, String shiftId, Json body);
  Future<void> checkConnection();
  Future<Person> signIn(String phone, String password, {bool remember = false});
  Future<Person?> restoreSession();
  Future<void> forgetSession();
  String? get rememberedPhone;
  bool get hasRememberedSession;
  String? get sessionUserId;
  Future<Json> sendDelivery(
    String companyId,
    String orderId,
    String dispatchId,
    String kind,
    Json body,
  );
  Future<CompanyAccess> loadCompany(String companyId);
  Future<DriverOrderPage> loadCompletedOrders(
    String companyId,
    String shiftId, {
    int page = 1,
  });
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  });
  Future<OperationalShift> openShift(
    String companyId,
    String branchId,
    String vehicleId,
    String operationId,
  );
  Future<OperationalShift> requestClose(
    String companyId,
    OperationalShift shift,
  );
  void clearSession();
}

class DriverApi implements DriverGateway {
  @override
  Future<DriverItinerary> loadItinerary(
    String companyId,
    String shiftId,
  ) async => DriverItinerary.fromJson(
    await _request('GET', '/tenants/$companyId/shifts/$shiftId/itinerary')
        as Json,
  );
  @override
  Future<DriverItinerary> reorderItinerary(
    String companyId,
    String shiftId,
    String version,
    List<String> dispatchIds,
  ) async => DriverItinerary.fromJson(
    await _request(
      'PUT',
      '/tenants/$companyId/shifts/$shiftId/itinerary',
      body: {'expectedVersion': version, 'dispatchIds': dispatchIds},
    ) as Json,
  );
  @override
  Future<DeliveryRoute> calculateItinerary(
    String companyId,
    String shiftId,
  ) async => DeliveryRoute.fromJson(
    await _request(
      'POST',
      '/tenants/$companyId/shifts/$shiftId/itinerary/route',
      body: {},
    ) as Json,
  );
  @override
  Future<DeliveryRoute> calculateRoute(
    String companyId,
    String orderId,
    String dispatchId,
  ) async => DeliveryRoute.fromJson(
    await _request(
      'POST',
      '/tenants/$companyId/orders/$orderId/dispatches/$dispatchId/route',
      body: {},
    ) as Json,
  );
  DriverApi(this._transport, {SessionStore? storage, DateTime Function()? now})
    : _storage = storage ?? const NoSessionStore(),
      _now = now ?? DateTime.now;
  final JsonTransport _transport;
  // The live connection asks for a fresh token at every handshake, using the same
  // serialized renewal and logout generation as HTTP. Tokens never enter a URL.
  Future<String> locationAccessToken() async {
    final generation = _generation;
    if (_refreshToken != null &&
        _expiresAt != null &&
        !_expiresAt!.isAfter(_now().toUtc().add(const Duration(seconds: 15)))) {
      await _refresh();
    }
    _checkGeneration(generation);
    if (_accessToken == null) {
      throw const ApiFailure(
        'Sua sessão terminou. Entre novamente.',
        status: 401,
      );
    }
    return _accessToken!;
  }

  @override
  Future<void> reportPosition(
    String companyId,
    String shiftId,
    Json body,
  ) async {
    await _request(
      'PUT',
      '/tenants/$companyId/shifts/$shiftId/position',
      body: body,
    );
  }

  final SessionStore _storage;
  final DateTime Function() _now;
  String? _accessToken;
  String? _refreshToken, _savedUserId;
  DateTime? _expiresAt;
  bool _remember = false;
  String? _rememberedPhone;
  Future<void>? _refreshing;
  Future<void> _storageQueue = Future.value();
  int _generation = 0;
  @override
  String? get rememberedPhone => _rememberedPhone;
  @override
  bool get hasRememberedSession => _remember && _refreshToken != null;
  @override
  String? get sessionUserId => _savedUserId;
  @override
  Future<void> checkConnection() async {
    try {
      final reply = await _transport.send(
        'GET',
        '/health/live',
        headers: const {'Cache-Control': 'no-cache, no-store'},
        timeout: const Duration(seconds: 8),
      );
      if (reply.status != 200 ||
          reply.body is! Json ||
          (reply.body as Json)['status'] != 'alive') {
        throw const ApiFailure(
          'Não foi possível confirmar a conexão com a central.',
          retryable: true,
          unavailable: true,
        );
      }
    } on IOException {
      throw const ApiFailure(
        'Sem conexão com a central.',
        retryable: true,
        unavailable: true,
      );
    } on TimeoutException {
      throw const ApiFailure(
        'A central demorou para responder.',
        retryable: true,
      );
    } on FormatException {
      throw const ApiFailure(
        'A central retornou uma resposta inesperada.',
        unavailable: true,
      );
    }
  }

  @override
  Future<Json> sendDelivery(
    String companyId,
    String orderId,
    String dispatchId,
    String kind,
    Json body,
  ) async => await _request(
    'POST',
    '/tenants/$companyId/orders/$orderId/dispatches/$dispatchId/$kind',
    body: body,
  ) as Json;

  Future<T> _stored<T>(Future<T> Function() action) {
    // A late token write must finish before logout deletes the saved session.
    final result = _storageQueue.then((_) => action());
    _storageQueue = result.then<void>(
      (_) {},
      onError: (Object _, StackTrace _) {},
    );
    return result;
  }

  @override
  void clearSession() {
    _generation++;
    _accessToken = null;
    _refreshToken = null;
    _expiresAt = null;
    _remember = false;
    _savedUserId = null;
    _rememberedPhone = null;
    _refreshing = null;
    _transport.clearCookies();
  }

  @override
  Future<void> forgetSession() {
    clearSession();
    return _stored(_storage.delete);
  }

  void _acceptTokens(Json token) {
    if (token['accessToken'] is! String ||
        (token['accessToken'] as String).isEmpty ||
        token['refreshToken'] is! String ||
        (token['refreshToken'] as String).isEmpty ||
        token['expiresIn'] is! int ||
        (token['expiresIn'] as int) <= 0) {
      throw const ApiFailure(
        'A central retornou uma sessão inválida. Entre novamente.',
      );
    }
    _accessToken = token['accessToken'] as String;
    _refreshToken = token['refreshToken'] as String;
    _expiresAt = _now().toUtc().add(
      Duration(seconds: token['expiresIn'] as int),
    );
  }

  Future<void> _persist(int generation) => _stored(() async {
    if (generation != _generation || !_remember || _savedUserId == null) return;
    await _storage.write(
      SavedLogin(
        userId: _savedUserId!,
        phone: _rememberedPhone!,
        accessToken: _accessToken!,
        refreshToken: _refreshToken!,
        expiresAt: _expiresAt!,
      ),
    );
  });

  void _checkGeneration(int generation) {
    if (generation != _generation) throw const ApiFailure('Acesso cancelado.');
  }

  Future<void> _refresh() {
    if (_refreshing case final pending?) return pending;
    final work = _renewTokens();
    _refreshing = work;
    return work.whenComplete(() {
      if (identical(_refreshing, work)) _refreshing = null;
    });
  }

  Future<void> _renewTokens() async {
    final generation = _generation, refresh = _refreshToken;
    if (refresh == null) {
      throw const ApiFailure(
        'Sua sessão terminou. Entre novamente.',
        status: 401,
      );
    }
    try {
      // Refresh may run after access expiry: obtain anonymous CSRF and omit Authorization on both calls.
      final csrf =
          await _request('GET', '/auth/csrf', authenticated: false) as Json;
      _checkGeneration(generation);
      final token = await _request(
        'POST',
        '/auth/refresh',
        authenticated: false,
        body: {'refreshToken': refresh},
        headers: {'X-CSRF-TOKEN': csrf['token'] as String},
      ) as Json;
      _checkGeneration(generation);
      _acceptTokens(token);
      await _persist(generation);
      _checkGeneration(generation);
    } on ApiFailure catch (failure) {
      if (generation == _generation &&
          (failure.status == 401 || failure.status == 403)) {
        await forgetSession();
      }
      rethrow;
    }
  }

  @override
  Future<Person?> restoreSession() async {
    clearSession();
    final generation = _generation;
    try {
      final saved = await _stored(_storage.read);
      _checkGeneration(generation);
      if (saved == null) return null;
      _accessToken = saved.accessToken;
      _refreshToken = saved.refreshToken;
      _expiresAt = saved.expiresAt;
      _remember = true;
      _rememberedPhone = saved.phone;
      _savedUserId = saved.userId;
      final me = await _request('GET', '/me') as Json;
      _checkGeneration(generation);
      if (me['isPlatformAdmin'] == true || me['id'] != saved.userId) {
        await forgetSession();
        throw const ApiFailure(
          'Não foi possível confirmar o acesso salvo. Entre novamente.',
        );
      }
      final person = Person.fromJson(me);
      _rememberedPhone = person.phone;
      await _persist(generation);
      _checkGeneration(generation);
      return person;
    } on ApiFailure catch (failure) {
      if (generation == _generation &&
          (failure.status == 401 || failure.status == 403)) {
        await forgetSession();
      }
      rethrow;
    } on FormatException {
      if (generation == _generation) await forgetSession();
      throw const ApiFailure(
        'O acesso salvo não está disponível. Entre novamente.',
      );
    } catch (_) {
      throw const ApiFailure(
        'Não foi possível recuperar o acesso salvo. Entre novamente.',
      );
    }
  }

  Future<dynamic> _request(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
    bool authenticated = true,
    bool allowRefresh = true,
  }) async {
    final generation = _generation;
    try {
      if (authenticated &&
          allowRefresh &&
          _refreshToken != null &&
          _expiresAt != null &&
          !_expiresAt!.isAfter(
            _now().toUtc().add(const Duration(seconds: 15)),
          )) {
        await _refresh();
        _checkGeneration(generation);
      }
      final reply = await _transport.send(
        method,
        '/api/v1$path',
        body: body,
        headers: {
          if (authenticated && _accessToken != null)
            'Authorization': 'Bearer $_accessToken',
          ...headers,
        },
      );
      _checkGeneration(generation);
      if (reply.status == 401 &&
          authenticated &&
          allowRefresh &&
          _refreshToken != null) {
        await _refresh();
        _checkGeneration(generation);
        return await _request(
          method,
          path,
          body: body,
          headers: headers,
          allowRefresh: false,
        );
      }
      if (reply.status == 401) {
        throw const ApiFailure(
          'Sua sessão terminou. Entre novamente.',
          status: 401,
        );
      }
      if (reply.status == 403 || reply.status == 404) {
        throw ApiFailure(
          'Acesso indisponível. Entre novamente ou fale com o responsável.',
          status: reply.status,
        );
      }
      if (reply.status == 429) {
        throw const ApiFailure(
          'Muitas tentativas. Aguarde um minuto e tente novamente.',
          status: 429,
          retryable: true,
        );
      }
      if (reply.status == 409) {
        final code = (reply.body is Json) ? (reply.body as Json)['code'] : null;
        throw ApiFailure(switch (code) {
          'shift_unavailable' => 'Você ou o veículo já possuem um turno ativo. Atualize e confira sua operação.',
          'shift_unit_unavailable' =>
            'Esta filial está inativa. Fale com a central.',
          'shift_vehicle_unavailable' =>
            'O veículo está indisponível. Atualize a lista.',
          'shift_version_conflict' =>
            'O turno foi alterado. Atualize antes de continuar.',
          'delivery_cargo_insufficient' => 'As quantidades informadas excedem a carga disponível para esta viagem. Atualize a carga e confirme somente o que foi entregue; o saldo continuará pendente.',
          'delivery_quantities_invalid' => 'Confira as quantidades e a autorização de devolução posterior desta viagem.',
          'delivery_container_returns_invalid' => 'O saldo de recipientes deste cliente mudou. O registro ficou preservado para conferência; atualize os dados e fale com a central.',
          'delivery_payment_invalid' => 'Confira o valor recebido e a autorização de pagamento posterior do cliente.',
          'delivery_version_conflict' ||
          'delivery_state_conflict' ||
          'delivery_operation_conflict' => 'A viagem foi alterada na central. O registro está preservado para conferência; fale com o responsável.',
          _ => 'A operação mudou. Atualize os dados antes de continuar.',
        }, status: 409);
      }
      if (reply.status < 200 || reply.status >= 300) {
        throw ApiFailure(
          'Não foi possível concluir. Tente novamente em instantes.',
          status: reply.status,
          retryable: reply.status >= 500,
        );
      }
      return reply.body;
    } on HandshakeException {
      throw const ApiFailure(
        'Não foi possível validar o certificado da central. Verifique a configuração do ambiente.',
        retryable: true,
        unavailable: true,
      );
    } on SocketException {
      throw const ApiFailure(
        'Sem conexão com a central. Confira sua conexão e tente novamente.',
        retryable: true,
      );
    } on TimeoutException {
      throw const ApiFailure(
        'A central demorou para responder. Tente novamente.',
        retryable: true,
      );
    } on FormatException {
      throw const ApiFailure(
        'A central retornou uma resposta inesperada. Tente novamente.',
        retryable: true,
        unavailable: true,
      );
    } on HttpException {
      throw const ApiFailure(
        'A conexão com a central foi interrompida. Tente novamente.',
        retryable: true,
      );
    }
  }

  @override
  Future<Person> signIn(
    String phone,
    String password, {
    bool remember = false,
  }) async {
    clearSession();
    final generation = _generation;
    try {
      await _stored(_storage.delete);
      _checkGeneration(generation);
      final csrf =
          await _request('GET', '/auth/csrf', authenticated: false) as Json;
      final token = await _request(
        'POST',
        '/auth/company-login?useCookies=false',
        body: {'phoneNumber': phone, 'password': password},
        headers: {'X-CSRF-TOKEN': csrf['token'] as String},
        authenticated: false,
      ) as Json;
      if (generation != _generation) {
        throw const ApiFailure('Acesso cancelado.');
      }
      _acceptTokens(token);
      final me = await _request('GET', '/me') as Json;
      if (generation != _generation) {
        throw const ApiFailure('Acesso cancelado.');
      }
      if (me['isPlatformAdmin'] == true) {
        throw const ApiFailure(
          'Use uma conta de empresa para entrar no aplicativo.',
        );
      }
      final person = Person.fromJson(me);
      _savedUserId = person.id;
      _rememberedPhone = person.phone;
      _remember = remember;
      try {
        await _persist(generation);
      } catch (_) {
        throw const ApiFailure(
          'Não foi possível salvar o acesso neste aparelho. Desmarque Lembrar meu acesso e tente novamente.',
        );
      }
      _checkGeneration(generation);
      return person;
    } on ApiFailure catch (error) {
      if (generation == _generation) clearSession();
      if (error.status == 401) {
        throw const ApiFailure(
          'Celular ou senha incorretos. Confira seus dados e tente novamente.',
        );
      }
      rethrow;
    } catch (_) {
      if (generation == _generation) clearSession();
      throw const ApiFailure('Não foi possível entrar. Tente novamente.');
    }
  }

  @override
  Future<CompanyAccess> loadCompany(String companyId) async {
    final scope = CompanyScope.fromJson(
      await _request('GET', '/tenants/$companyId/context') as Json,
    );
    if (scope.companyId != companyId) {
      throw const ApiFailure('Não foi possível confirmar o acesso à empresa.');
    }
    final rows =
        await _request('GET', '/tenants/$companyId/units') as List<dynamic>;
    final branches = rows
        .cast<Json>()
        .where(
          (row) =>
              row['isActive'] == true &&
              (scope.allBranches || scope.branchIds.contains(row['id'])),
        )
        .map(Branch.fromJson)
        .toList(growable: false);
    return CompanyAccess(scope, branches);
  }

  @override
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  }) async {
    final reference = await _request('GET', '/me/active-shift');
    final active = reference == null
        ? null
        : ActiveShift.fromJson(reference as Json);
    final mine = active?.companyId == companyId && active?.branchId == branchId
        ? await _request('GET', '/tenants/$companyId/shifts/mine')
        : null;
    final rows = active == null
        ? await _request(
            'GET',
            '/tenants/$companyId/shifts/vehicles?unitId=$branchId',
          ) as List<dynamic>
        : <dynamic>[];
    final cargo = mine == null
        ? <dynamic>[]
        : ((await _request(
                'GET',
                '/tenants/$companyId/shifts/${(mine as Json)['id']}/cargo',
              )) as Json)['balances']
              as List<dynamic>;
    final orders = mine == null
        ? null
        : await _request(
            'GET',
            '/tenants/$companyId/shifts/${(mine as Json)['id']}/orders?page=$ordersPage&status=active',
          ) as Json;
    return OperationAccess(
      active,
      mine == null ? null : OperationalShift.fromJson(mine as Json),
      rows.cast<Json>().map(ShiftVehicle.fromJson).toList(growable: false),
      cargo: cargo
          .cast<Json>()
          .map(CargoBalance.fromJson)
          .toList(growable: false),
      orders: orders == null
          ? []
          : (orders['items'] as List<dynamic>)
                .cast<Json>()
                .map(DriverOrder.fromJson)
                .toList(growable: false),
      ordersTotal: orders?['total'] as int? ?? 0,
      ordersPage: orders?['page'] as int? ?? 1,
      activeOrdersOnly: true,
    );
  }

  @override
  Future<DriverOrderPage> loadCompletedOrders(
    String companyId,
    String shiftId, {
    int page = 1,
  }) async => DriverOrderPage.fromJson(
    await _request(
      'GET',
      '/tenants/$companyId/shifts/$shiftId/orders?page=$page&status=delivered',
    ) as Json,
  );

  @override
  Future<OperationalShift> openShift(
    String companyId,
    String branchId,
    String vehicleId,
    String operationId,
  ) async => OperationalShift.fromJson(
    await _request(
      'POST',
      '/tenants/$companyId/shifts',
      body: {
        'operationId': operationId,
        'unitId': branchId,
        'vehicleId': vehicleId,
      },
    ) as Json,
  );

  @override
  Future<OperationalShift> requestClose(
    String companyId,
    OperationalShift shift,
  ) async => OperationalShift.fromJson(
    await _request(
      'POST',
      '/tenants/$companyId/shifts/${shift.id}/close-requests',
      body: {'expectedVersion': shift.version},
    ) as Json,
  );
}
