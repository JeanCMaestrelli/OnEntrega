import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/session.dart';

import 'access_test.dart' as access;
import 'delivery_test.dart' as delivery;

class ConnectionGateway extends delivery.DeliveryGateway {
  int checks = 0, loads = 0;
  Completer<void>? pendingCheck;
  Completer<OperationAccess>? pendingLoad;
  ApiFailure? loadFailure, sendFailure;

  @override
  Future<void> checkConnection() async {
    checks++;
    if (pendingCheck != null) return pendingCheck!.future;
    if (!online) throw const ApiFailure('Offline', retryable: true);
  }

  @override
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  }) async {
    loads++;
    if (pendingLoad != null) return pendingLoad!.future;
    if (loadFailure != null) throw loadFailure!;
    return super.loadOperation(companyId, branchId, ordersPage: ordersPage);
  }

  @override
  Future<Json> sendDelivery(
    String companyId,
    String orderId,
    String dispatchId,
    String kind,
    Json body,
  ) async {
    if (sendFailure != null) throw sendFailure!;
    return super.sendDelivery(companyId, orderId, dispatchId, kind, body);
  }
}

Future<DriverSession> prepare(
  ConnectionGateway gateway, {
  DateTime Function()? now,
}) async {
  final session = DriverSession(
    gateway,
    local: delivery.LocalMemory(),
    now: now,
  );
  await session.signIn('41900000001', 'test-only');
  await session.selectCompany(access.a);
  await session.selectBranch(session.access!.branches.single);
  return session;
}

class ProbeTransport implements JsonTransport {
  JsonReply reply = const JsonReply(200, {'status': 'alive'});
  Object? failure;
  Duration? timeout;
  String? path;
  Map<String, String>? headers;
  @override
  void clearCookies() {}
  @override
  Future<JsonReply> send(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
    Duration timeout = const Duration(seconds: 25),
  }) async {
    this.path = path;
    this.headers = headers;
    this.timeout = timeout;
    if (failure != null) throw failure!;
    return reply;
  }
}

class WaitingClient extends Fake implements HttpClient {
  final request = WaitingRequest();
  Completer<HttpClientRequest>? opening;
  @override
  Future<HttpClientRequest> openUrl(String method, Uri url) async =>
      opening == null ? request : await opening!.future;
}

class WaitingRequest extends Fake implements HttpClientRequest {
  bool aborted = false;
  @override
  bool followRedirects = true;
  @override
  final headers = WaitingHeaders();
  @override
  final cookies = <Cookie>[];
  @override
  Future<HttpClientResponse> close() => Completer<HttpClientResponse>().future;
  @override
  void abort([Object? exception, StackTrace? stackTrace]) => aborted = true;
}

class WaitingHeaders extends Fake implements HttpHeaders {
  @override
  void set(String name, Object value, {bool preserveHeaderCase = false}) {}
}

void main() {
  testWidgets(
    'Idle checks are periodic, pause in background and resume immediately without reloading orders',
    (tester) async {
      final gateway = ConnectionGateway();
      final session = await prepare(gateway, now: tester.binding.clock.now);
      await tester.pumpWidget(DriverApp(session: session));
      await tester.pumpAndSettle();
      addTearDown(() async {
        tester.binding.handleAppLifecycleStateChanged(
          AppLifecycleState.resumed,
        );
        await tester.pumpWidget(const SizedBox.shrink());
        session.dispose();
      });
      final operation = session.operation;
      final loads = gateway.loads;
      expect(gateway.checks, 0);
      gateway.online = false;
      await tester.pump(const Duration(seconds: 30));
      await tester.pumpAndSettle();
      expect(gateway.checks, 1);
      expect(session.offline, isTrue);
      expect(find.text('Sem conexão'), findsOneWidget);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
      await tester.pump(const Duration(seconds: 60));
      expect(gateway.checks, 1);
      gateway.online = true;
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
      await tester.pumpAndSettle();
      expect(gateway.checks, 2);
      expect(session.offline, isFalse);
      expect(find.text('Conectado'), findsOneWidget);
      expect(gateway.loads, loads);
      expect(session.operation, same(operation));
      expect(tester.takeException(), isNull);
    },
  );

  test('Failed refresh preserves operation and distinguishes API errors from connection failure', () async {
    final gateway = ConnectionGateway();
    final session = await prepare(gateway);
    addTearDown(session.dispose);
    final operation = session.operation;
    gateway.online = false;
    await session.refreshOperation();
    expect(session.offline, isTrue);
    expect(session.operation, same(operation));
    gateway.online = true;
    for (final status in [403, 409, 429]) {
      gateway.loadFailure = ApiFailure(
        'Regra da API',
        status: status,
        retryable: status == 429,
      );
      await session.refreshOperation();
      expect(
        session.offline,
        isFalse,
        reason: 'HTTP $status is a response, not an outage',
      );
      expect(session.error, 'Regra da API');
      expect(session.operation, same(operation));
    }
    gateway.loadFailure = const ApiFailure(
      'Servidor indisponível',
      status: 503,
      retryable: true,
    );
    await session.refreshOperation();
    expect(session.offline, isTrue);
    gateway.loadFailure = null;
    await session.refreshOperation();
    expect(session.offline, isFalse);
    expect(session.error, isNull);
  });

  test('Checks are single flight and late results cannot override a newer request, company or logout', () async {
    final gateway = ConnectionGateway();
    final session = await prepare(gateway);
    addTearDown(session.dispose);
    gateway.pendingCheck = Completer<void>();
    final old = session.checkConnection(force: true);
    await session.checkConnection(force: true);
    expect(gateway.checks, 1);
    await session.refreshOperation();
    gateway.pendingCheck!.completeError(
      const ApiFailure('Offline', retryable: true),
    );
    await old;
    expect(session.offline, isFalse);
    gateway.pendingCheck = Completer<void>();
    final anotherCompany = session.checkConnection(force: true);
    session.changeCompany();
    gateway.pendingCheck!.completeError(
      const ApiFailure('Offline', retryable: true),
    );
    await anotherCompany;
    expect(session.offline, isFalse);
    expect(session.company, isNull);
    gateway.pendingCheck = Completer<void>();
    final loggedOut = session.checkConnection(force: true);
    await session.signOut();
    gateway.pendingCheck!.completeError(
      const ApiFailure('Offline', retryable: true),
    );
    await loggedOut;
    expect(session.offline, isFalse);
    expect(session.person, isNull);
  });

  test('An in-flight check from before backgrounding is ignored and checked again on resume', () async {
    final gateway = ConnectionGateway();
    final session = await prepare(gateway);
    addTearDown(session.dispose);
    gateway.pendingCheck = Completer<void>();
    final old = session.checkConnection(force: true);
    final response = gateway.pendingCheck!;
    session.setForeground(false);
    session.setForeground(true);
    gateway.pendingCheck = null;
    response.completeError(const ApiFailure('Old outage', retryable: true));
    await old;
    await Future<void>.microtask(() {});
    expect(gateway.checks, 2);
    expect(session.offline, isFalse);
  });

  test('Transient send failures keep the queue retryable and recovered connection sends the same operation once', () async {
    final gateway = ConnectionGateway();
    final session = await prepare(gateway);
    addTearDown(session.dispose);
    gateway.sendFailure = const ApiFailure(
      'Servidor indisponível',
      status: 503,
      retryable: true,
    );
    expect(await session.recordDelivery(delivery.order), isTrue);
    await delivery.idle(session);
    expect(session.offline, isTrue);
    final command = session.commands.single;
    expect(command.failure, isNull);
    final operationId = command.body['operationId'];
    gateway.sendFailure = null;
    await session.checkConnection(force: true);
    expect(session.offline, isFalse);
    expect(session.commands, isEmpty);
    expect(gateway.applied.keys, [operationId]);
    expect(
      gateway.checks,
      0,
      reason: 'A real pending send replaces the heartbeat',
    );
    expect(
      session.visibleOperation!.orders.first.dispatchStatus,
      'in_delivery',
    );
  });

  test('Manual refresh cannot invalidate synchronization while its final operation reload is pending', () async {
    final gateway = ConnectionGateway();
    final session = await prepare(gateway);
    addTearDown(session.dispose);
    gateway.pendingLoad = Completer<OperationAccess>();
    final before = gateway.loads;
    expect(await session.recordDelivery(delivery.order), isTrue);
    for (var i = 0; i < 100 && gateway.loads == before; i++) {
      await Future<void>.microtask(() {});
    }
    expect(gateway.loads, before + 1);
    expect(session.commands, isEmpty);
    expect(session.syncing, isTrue);
    final loads = gateway.loads;
    await session.refreshOperation();
    expect(gateway.loads, loads);
    gateway.pendingLoad!.complete(gateway.operation);
    await delivery.idle(session);
    gateway.pendingLoad = null;
    await session.refreshOperation();
    expect(gateway.loads, loads + 1);
    expect(session.syncing, isFalse);
  });

  test('Revoked deliveries stay pending for review rather than being replayed by a heartbeat', () async {
    final gateway = ConnectionGateway();
    final session = await prepare(gateway);
    addTearDown(session.dispose);
    gateway.sendFailure = const ApiFailure('Acesso revogado', status: 404);
    expect(await session.recordDelivery(delivery.order), isTrue);
    await delivery.idle(session);
    expect(session.commands.single.failure, 'Acesso revogado');
    expect(session.offline, isFalse);
    gateway.sendFailure = null;
    await session.checkConnection(force: true);
    expect(session.commands.single.failure, 'Acesso revogado');
    expect(gateway.applied, isEmpty);
    expect(gateway.checks, 1);
  });

  test('Connection probe is bounded, anonymous and validates the expected API response', () async {
    final transport = ProbeTransport();
    final api = DriverApi(transport);
    await api.checkConnection();
    expect(transport.path, '/health/live');
    expect(transport.timeout, const Duration(seconds: 8));
    expect(transport.headers!['Authorization'], isNull);
    expect(transport.headers!['Cache-Control'], contains('no-cache'));
    for (final reply in [
      const JsonReply(200, {'status': 'unrelated'}),
      const JsonReply(302, null),
      const JsonReply(503, null),
    ]) {
      transport.reply = reply;
      await expectLater(
        api.checkConnection(),
        throwsA(
          isA<ApiFailure>().having(
            (f) => f.isCommunicationFailure,
            'outage',
            isTrue,
          ),
        ),
      );
    }
    for (final failure in [
      const SocketException('offline'),
      TimeoutException('timeout'),
      const HandshakeException('TLS'),
      const FormatException('invalid response'),
    ]) {
      transport.failure = failure;
      await expectLater(
        api.checkConnection(),
        throwsA(
          isA<ApiFailure>().having(
            (f) => f.isCommunicationFailure,
            'outage',
            isTrue,
          ),
        ),
      );
    }
  });

  testWidgets(
    'Transport aborts requests at the whole-request deadline, including requests that open late',
    (tester) async {
      for (final lateOpening in [false, true]) {
        final client = WaitingClient();
        if (lateOpening) client.opening = Completer<HttpClientRequest>();
        final transport = IoJsonTransport(
          Uri.parse('https://localhost:7241'),
          client,
        );
        final response = transport.send(
          'GET',
          '/health/live',
          timeout: const Duration(seconds: 8),
        );
        final expectation = expectLater(
          response,
          throwsA(isA<TimeoutException>()),
        );
        await tester.pump(const Duration(seconds: 8));
        await expectation;
        if (lateOpening) {
          client.opening!.complete(client.request);
          await tester.pump();
        }
        expect(client.request.aborted, isTrue);
      }
    },
  );
}
