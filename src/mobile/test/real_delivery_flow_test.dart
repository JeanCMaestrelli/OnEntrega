import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/session.dart';

import 'delivery_test.dart' show LocalMemory;
import 'support/memory_session_store.dart';

// Faults surround the real HTTP transport, so successful writes still reach .NET
// and PostgreSQL. This test is opt-in and accepts only the disposable BrowserHost.
class _DeliveryTransport implements JsonTransport {
  _DeliveryTransport(this.inner);
  final JsonTransport inner;
  bool online = true, loseCompletion = false;
  final completionAttempts = <Json>[];
  @override
  void clearCookies() => inner.clearCookies();
  @override
  Future<JsonReply> send(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
    Duration timeout = const Duration(seconds: 25),
  }) async {
    if (!online) throw const SocketException('Test-only connection outage');
    if (path.endsWith('/complete')) completionAttempts.add(body!);
    final reply = await inner.send(
      method,
      path,
      body: body,
      headers: headers,
      timeout: timeout,
    );
    if (loseCompletion && path.endsWith('/complete') && reply.status == 200) {
      loseCompletion = false;
      online = false;
      throw const SocketException('Test-only lost committed response');
    }
    return reply;
  }
}

Future<void> _idle(DriverSession session) async {
  final deadline = DateTime.now().add(const Duration(seconds: 20));
  while (session.syncing && DateTime.now().isBefore(deadline)) {
    await Future<void>.delayed(const Duration(milliseconds: 20));
  }
  expect(session.syncing, isFalse);
}

void main() {
  const enabled = bool.fromEnvironment('TEST_REAL_DELIVERY_FLOW');
  test(
    'real central and app preserve routes, stock and debts through partial offline delivery and a lost response',
    () async {
      expect(
        const String.fromEnvironment('API_BASE_URL'),
        'https://localhost:7243',
      );
      const password = 'Test-Only-Strong-Password-2026!';
      final centralTransport = IoJsonTransport.fromEnvironment();
      final central = DriverApi(centralTransport);
      final owner = await central.signIn('41900000001', password);
      expect(owner.companies.single.name, 'DISTRIBUIDORA A');
      final company = owner.companies.single.id;
      final root = '/api/v1/tenants/$company';
      final branch = (await central.loadCompany(company)).branches.single;
      Future<dynamic> request(String method, String path, [Json? body]) async {
        final reply = await centralTransport.send(
          method,
          root + path,
          body: body,
          headers: {
            'Authorization': 'Bearer ${await central.locationAccessToken()}',
          },
        );
        expect(
          reply.status,
          inInclusiveRange(200, 299),
          reason: '$method $path: ${reply.body}',
        );
        return reply.body;
      }

      final platform = IoJsonTransport.fromEnvironment();
      final csrf = await platform.send('GET', '/api/v1/auth/csrf');
      final login = await platform.send(
        'POST',
        '/api/v1/auth/login?useCookies=false',
        headers: {'X-CSRF-TOKEN': csrf.body['token'] as String},
        body: {'email': 'platform@test.invalid', 'password': password},
      );
      expect(login.status, 200);
      final person = await platform.send(
        'POST',
        '/api/v1/platform/users',
        headers: {'Authorization': 'Bearer ${login.body['accessToken']}'},
        body: {
          'name': 'ENTREGADOR FLUXO APP',
          'phoneNumber': '41998880788',
          'password': password,
        },
      );
      expect(person.status, 200);
      final roles = await request('GET', '/roles') as List;
      await request('POST', '/members', {
        'userId': person.body['id'],
        'roleId': roles.cast<Json>().singleWhere(
          (r) => r['name'] == 'Entregador',
        )['id'],
        'allUnits': false,
        'unitIds': [branch.id],
      });
      await request('POST', '/vehicles', {
        'name': 'MOTO FLUXO',
        'plate': 'FLW1A23',
        'type': 'motorcycle',
        'unitId': branch.id,
      });
      final product = await request('POST', '/products', {
        'code': 'APP-GAS',
        'name': 'GAS FLUXO',
        'exchangePrice': 120,
      }) as Json;
      final address = <String, dynamic>{
        'postalCode': '80000000',
        'street': 'RUA TESTE',
        'number': '10',
        'neighborhood': 'CENTRO',
        'city': 'CURITIBA',
        'state': 'PR',
      };
      final customer = await request('POST', '/customers', {
        'name': 'CLIENTE FLUXO',
        'phoneNumber': '41998880789',
        'allowPayLater': true,
        'allowContainerReturnLater': true,
        'addresses': [
          {
            'label': 'CASA',
            'isPrimary': true,
            'addressDetails': address,
            'location': {
              'latitude': -25.43,
              'longitude': -49.275,
              'provider': 'manual',
              'confirmedAddress': address,
            },
          },
        ],
      }) as Json;
      final local = LocalMemory(), credentials = MemorySessionStore();
      final transport = _DeliveryTransport(IoJsonTransport.fromEnvironment());
      var api = DriverApi(transport, storage: credentials);
      var session = DriverSession(api, local: local);
      try {
        await session.signIn('41998880788', password, remember: true);
        expect(session.error, isNull);
        await session.selectCompany(session.person!.companies.single);
        await session.selectBranch(session.access!.branches.single);
        await session.openShift(session.operation!.vehicles.single);
        expect(session.error, isNull);
        final shift = session.operation!.shift!.id;
        await request('POST', '/inventory/movements', {
          'operationId': DriverSession.operationId(),
          'unitId': branch.id,
          'productId': product['id'],
          'kind': 'entry',
          'fullQuantity': 10,
          'emptyQuantity': 0,
          'reason': 'TESTE ISOLADO',
          'expectedVersion': 0,
        });
        Future<void> load(int quantity) async {
          final cargo = await request('GET', '/shifts/$shift/cargo') as Json;
          final stock = await request(
            'GET',
            '/inventory/balances/${product['id']}?unitId=${branch.id}',
          ) as Json;
          await request('POST', '/shifts/$shift/cargo', {
            'operationId': DriverSession.operationId(),
            'productId': product['id'],
            'kind': 'load',
            'fullQuantity': quantity,
            'emptyQuantity': 0,
            'reason': 'TESTE ISOLADO',
            'expectedCargoVersion': (cargo['balances'] as List).isEmpty
                ? 0
                : (cargo['balances'] as List).single['version'],
            'expectedStockVersion': stock['version'],
          });
        }

        await load(2);
        final order = await request('POST', '/orders', {
          'operationId': DriverSession.operationId(),
          'details': {
            'unitId': branch.id,
            'customerId': customer['id'],
            'customerAddressId': (customer['addresses'] as List).single['id'],
            'source': 'whatsapp',
            'paymentTiming': 'on_delivery',
            'paymentMethod': 'unspecified',
            'items': [
              {
                'productId': product['id'],
                'mode': 'exchange',
                'quantity': 3,
                'deferredContainerQuantity': 0,
                'expectedProductVersion': product['version'],
              },
            ],
          },
        }) as Json;
        final orderPath = '/orders/${order['id']}';
        expect(
          (await request(
            'GET',
            '/inventory/balances/${product['id']}?unitId=${branch.id}',
          ))['fullQuantity'],
          8,
        );
        await request('POST', '$orderPath/assign', {
          'operationId': DriverSession.operationId(),
          'shiftId': shift,
          'expectedVersion': order['version'],
        });
        await session.refreshOperation();
        var trip = session.visibleOperation!.orders.single;
        expect(trip.destination?.latitude, -25.43);
        expect(trip.pendingCargo.single.full, 1);
        await api.reportPosition(company, shift, {
          'latitude': -25.425,
          'longitude': -49.281,
          'accuracy': 5,
          'capturedAt': DateTime.now().toUtc().toIso8601String(),
          'isMocked': true,
        });
        final route = await session.loadDeliveryRoute(
          trip.id,
          trip.dispatchId!,
        );
        expect(route.destination, trip.destination);
        expect(route.origin.latitude, -25.425);
        expect(route.mode, 'motorcycle');
        expect(route.distanceMeters, 1750);
        expect(await session.recordDelivery(trip), isTrue);
        await _idle(session);
        trip = session.visibleOperation!.orders.singleWhere(
          (o) => o.dispatchStatus == 'in_delivery',
        );
        expect(session.deliveryActionBlocker(trip), contains('Carregue'));
        await load(1);
        await session.refreshOperation();
        trip = session.visibleOperation!.orders.singleWhere(
          (o) => o.dispatchStatus == 'in_delivery',
        );
        expect(session.deliveryActionBlocker(trip), isNull);
        transport.loseCompletion = true;
        expect(
          await session.recordDelivery(
            trip,
            items: [
              {
                'orderItemId': trip.lines.single.id,
                'deliveredQuantity': 1,
                'collectedQuantity': 0,
              },
            ],
          ),
          isTrue,
        );
        await _idle(session);
        expect(session.commands, hasLength(1));
        expect(session.offline, isTrue);
        final pendingId = session.commands.single.body['operationId'];
        session.dispose();
        api = DriverApi(transport, storage: credentials);
        session = DriverSession(api, local: local);
        await session.restoreSavedAccess();
        expect(session.offline, isTrue);
        expect(session.commands.single.body['operationId'], pendingId);
        expect(
          session.visibleOperation!.orders
              .singleWhere((o) => o.dispatchStatus == 'assigned')
              .destination,
          route.destination,
        );
        await _idle(session);
        transport.online = true;
        await session.checkConnection(force: true);
        expect(session.commands, isEmpty, reason: session.syncError);
        expect(transport.completionAttempts, hasLength(2));
        expect(
          transport.completionAttempts[1],
          transport.completionAttempts[0],
        );
        trip = session.visibleOperation!.orders.singleWhere(
          (o) => o.dispatchStatus == 'assigned',
        );
        expect(trip.lines.single.quantity, 2);
        expect(trip.containerReturnBalances[product['id']], 1);
        expect(await session.recordDelivery(trip), isTrue);
        await _idle(session);
        trip = session.visibleOperation!.orders.singleWhere(
          (o) => o.dispatchStatus == 'in_delivery',
        );
        expect(
          await session.recordDelivery(
            trip,
            items: [
              {
                'orderItemId': trip.lines.single.id,
                'deliveredQuantity': 2,
                'collectedQuantity': 2,
              },
            ],
            containerReturns: [
              {'productId': product['id'], 'quantity': 1},
            ],
            paidCents: 24000,
            paymentMethod: 'pix',
          ),
          isTrue,
        );
        await _idle(session);
        expect(session.commands, isEmpty, reason: session.syncError);
        final finalOrder = await request('GET', orderPath) as Json;
        expect(finalOrder['status'], 'delivered');
        expect(finalOrder['deliveredAmount'], 360);
        expect(finalOrder['paidAmount'], 240);
        expect(finalOrder['dispatches'], hasLength(2));
        final cargo = await request('GET', '/shifts/$shift/cargo') as Json;
        expect((cargo['balances'] as List).single['fullQuantity'], 0);
        expect((cargo['balances'] as List).single['emptyQuantity'], 3);
        expect(
          (cargo['movements'] as List).where((m) => m['kind'] == 'delivery'),
          hasLength(2),
        );
        expect(
          (await request(
            'GET',
            '/customers/${customer['id']}/containers?unitId=${branch.id}&status=pending',
          ))['items'],
          isEmpty,
        );
        await expectLater(
          api.calculateRoute(company, trip.id, trip.dispatchId!),
          throwsA(isA<ApiFailure>().having((e) => e.status, 'status', 404)),
        );
        final foreign = DriverApi(IoJsonTransport.fromEnvironment());
        try {
          await foreign.signIn('41900000002', password);
          await expectLater(
            foreign.loadCompany(company),
            throwsA(isA<ApiFailure>().having((e) => e.status, 'status', 404)),
          );
        } finally {
          foreign.clearSession();
        }
      } finally {
        session.dispose();
        central.clearSession();
      }
    },
    skip: !enabled,
    timeout: const Timeout(Duration(minutes: 2)),
  );
}
