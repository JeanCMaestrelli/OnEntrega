import 'dart:async';
import 'dart:io';

import 'json_transport.dart';
import 'models.dart';

class ApiFailure implements Exception {
  const ApiFailure(this.message, {this.status});
  final String message;
  final int? status;
  @override
  String toString() => message;
}

abstract interface class DriverGateway {
  Future<Person> signIn(String phone, String password);
  Future<CompanyAccess> loadCompany(String companyId);
  Future<OperationAccess> loadOperation(String companyId, String branchId);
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
  DriverApi(this._transport);
  final JsonTransport _transport;
  String? _accessToken;
  int _generation = 0;

  @override
  void clearSession() {
    _generation++;
    _accessToken = null;
    _transport.clearCookies();
  }

  Future<dynamic> _request(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
  }) async {
    try {
      final reply = await _transport.send(
        method,
        '/api/v1$path',
        body: body,
        headers: {
          if (_accessToken != null) 'Authorization': 'Bearer $_accessToken',
          ...headers,
        },
      );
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
          _ => 'A operação mudou. Atualize os dados antes de continuar.',
        }, status: 409);
      }
      if (reply.status < 200 || reply.status >= 300) {
        throw ApiFailure(
          'Não foi possível concluir. Tente novamente em instantes.',
          status: reply.status,
        );
      }
      return reply.body;
    } on HandshakeException {
      throw const ApiFailure(
        'Não foi possível validar o certificado da central. Verifique a configuração do ambiente.',
      );
    } on SocketException {
      throw const ApiFailure(
        'Sem conexão com a central. Confira sua conexão e tente novamente.',
      );
    } on TimeoutException {
      throw const ApiFailure(
        'A central demorou para responder. Tente novamente.',
      );
    } on FormatException {
      throw const ApiFailure(
        'A central retornou uma resposta inesperada. Tente novamente.',
      );
    } on HttpException {
      throw const ApiFailure(
        'A conexão com a central foi interrompida. Tente novamente.',
      );
    }
  }

  @override
  Future<Person> signIn(String phone, String password) async {
    clearSession();
    final generation = _generation;
    try {
      final csrf = await _request('GET', '/auth/csrf') as Json;
      final token = await _request(
        'POST',
        '/auth/company-login?useCookies=false',
        body: {'phoneNumber': phone, 'password': password},
        headers: {'X-CSRF-TOKEN': csrf['token'] as String},
      ) as Json;
      if (generation != _generation) {
        throw const ApiFailure('Acesso cancelado.');
      }
      _accessToken = token['accessToken'] as String;
      final me = await _request('GET', '/me') as Json;
      if (generation != _generation) {
        throw const ApiFailure('Acesso cancelado.');
      }
      if (me['isPlatformAdmin'] == true) {
        throw const ApiFailure(
          'Use uma conta de empresa para entrar no aplicativo.',
        );
      }
      return Person.fromJson(me);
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
    String branchId,
  ) async {
    final reference = await _request('GET', '/me/active-shift');
    final active = reference == null
        ? null
        : ActiveShift.fromJson(reference as Json);
    final mine = active?.companyId == companyId
        ? await _request('GET', '/tenants/$companyId/shifts/mine')
        : null;
    final rows = active == null
        ? await _request(
            'GET',
            '/tenants/$companyId/shifts/vehicles?unitId=$branchId',
          ) as List<dynamic>
        : <dynamic>[];
    return OperationAccess(
      active,
      mine == null ? null : OperationalShift.fromJson(mine as Json),
      rows.cast<Json>().map(ShiftVehicle.fromJson).toList(growable: false),
    );
  }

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
