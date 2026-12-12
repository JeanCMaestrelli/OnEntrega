import 'dart:async';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/data/route_models.dart';
import 'package:onentrega_driver/session.dart';
import 'package:onentrega_driver/order_details_page.dart';

const a = Company(id: 'a', name: 'EMPRESA A');
const b = Company(id: 'b', name: 'EMPRESA B');
const person = Person(
  id: 'p',
  name: 'PESSOA DE TESTE',
  phone: '41900000001',
  companies: [a, b],
);
CompanyAccess access(String id) => CompanyAccess(
  CompanyScope(
    companyId: id,
    allBranches: false,
    branchIds: ['$id-1'],
    permissions: ['units.read'],
  ),
  [Branch(id: '$id-1', name: 'FILIAL $id', address: 'RUA DE TESTE, 100')],
);

class FakeTransport implements JsonTransport {
  FakeTransport(this.replies);
  final List<JsonReply> replies;
  final calls =
      <
        ({String method, String path, Json? body, Map<String, String> headers})
      >[];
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
    calls.add((method: method, path: path, body: body, headers: headers));
    return replies.removeAt(0);
  }
}

class FakeGateway implements DriverGateway {
  @override
  Future<DriverItinerary> loadItinerary(
    String companyId,
    String shiftId,
  ) async => throw UnimplementedError();
  @override
  Future<DriverItinerary> reorderItinerary(
    String companyId,
    String shiftId,
    String version,
    List<String> dispatchIds,
  ) async => throw UnimplementedError();
  @override
  Future<DeliveryRoute> calculateItinerary(
    String companyId,
    String shiftId,
  ) async => throw UnimplementedError();
  @override
  Future<DeliveryRoute> calculateRoute(
    String companyId,
    String orderId,
    String dispatchId,
  ) async => throw UnimplementedError();
  @override
  Future<void> reportPosition(
    String companyId,
    String shiftId,
    Json body,
  ) async {}
  @override
  Future<void> checkConnection() async {}
  @override
  String? get sessionUserId => 'p';
  @override
  Future<Json> sendDelivery(
    String companyId,
    String orderId,
    String dispatchId,
    String kind,
    Json body,
  ) async => throw UnimplementedError();
  final pending = <String, Completer<CompanyAccess>>{};
  int cleared = 0;
  int logins = 0;
  OperationAccess operation = const OperationAccess(null, null, [
    ShiftVehicle('v', 'MOTO AZUL', 'ABC1D23'),
  ]);
  Completer<OperationAccess>? pendingOperation;
  bool failNextOpen = false;
  final openIds = <String>[];
  @override
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  }) async =>
      pendingOperation == null ? operation : await pendingOperation!.future;
  int completedRequests = 0;
  bool failCompleted = false;
  Completer<DriverOrderPage>? pendingCompleted;
  @override
  Future<DriverOrderPage> loadCompletedOrders(
    String companyId,
    String shiftId, {
    int page = 1,
  }) async {
    completedRequests++;
    if (failCompleted) throw const ApiFailure('Sem conexão', retryable: true);
    if (pendingCompleted != null) return pendingCompleted!.future;
    final rows = operation.orders
        .where((o) => o.dispatchStatus == 'delivered')
        .toList();
    return DriverOrderPage(
      rows.skip((page - 1) * 20).take(20).toList(),
      rows.length,
      page,
    );
  }

  @override
  Future<OperationalShift> openShift(
    String companyId,
    String branchId,
    String vehicleId,
    String operationId,
  ) async {
    openIds.add(operationId);
    final shift = OperationalShift(
      id: operationId,
      branchId: branchId,
      branchName: 'FILIAL a',
      vehicleName: 'MOTO AZUL',
      vehiclePlate: 'ABC1D23',
      vehicleType:
          operation.vehicles
              .where((v) => v.id == vehicleId)
              .firstOrNull
              ?.type ??
          'other',
      status: 'open',
      openedAt: DateTime.utc(2026, 11, 26, 15),
      version: 1,
    );
    operation = OperationAccess(
      ActiveShift(shift.id, companyId, branchId),
      shift,
      [],
    );
    if (failNextOpen) {
      failNextOpen = false;
      throw const ApiFailure('Sem resposta');
    }
    return shift;
  }

  @override
  Future<OperationalShift> requestClose(
    String companyId,
    OperationalShift shift,
  ) async {
    final closing = OperationalShift(
      id: shift.id,
      branchId: shift.branchId,
      branchName: shift.branchName,
      vehicleName: shift.vehicleName,
      vehiclePlate: shift.vehiclePlate,
      vehicleType: shift.vehicleType,
      status: 'closing',
      openedAt: shift.openedAt,
      version: 2,
    );
    operation = OperationAccess(
      ActiveShift(shift.id, companyId, shift.branchId),
      closing,
      [],
    );
    return closing;
  }

  @override
  Future<Person> signIn(
    String phone,
    String password, {
    bool remember = false,
  }) async {
    logins++;
    return person;
  }

  @override
  Future<Person?> restoreSession() async => null;
  @override
  Future<void> forgetSession() async => clearSession();
  @override
  String? get rememberedPhone => null;
  @override
  bool get hasRememberedSession => false;

  @override
  Future<CompanyAccess> loadCompany(String id) =>
      (pending[id] = Completer<CompanyAccess>()).future;
  @override
  void clearSession() {
    cleared++;
  }
}

void main() {
  final assignedOrder = {
    'id': 'order-1',
    'dispatchId': 'trip-1',
    'dispatchNumber': 1,
    'number': 1,
    'customerName': 'CLIENTE TESTE',
    'customerPhoneNumber': '41999997777',
    'address': {
      'label': 'CASA',
      'addressDetails': {
        'street': 'RUA TESTE',
        'number': '10',
        'neighborhood': 'CENTRO',
        'city': 'CURITIBA',
        'state': 'PR',
        'postalCode': '80000000',
      },
      'reference': 'PORTAO AZUL',
    },
    'paymentTiming': 'later',
    'allowContainerReturnLaterSnapshot': true,
    'paymentMethod': 'pix',
    'total': 1200.5,
    'notes': 'CUIDADO COM O PORTAO',
    'assignment': {
      'pendingCargo': [
        {
          'productId': 'water',
          'productName': 'AGUA 20L',
          'missingFull': 0,
          'missingEmpty': 1,
        },
      ],
    },
    'items': [
      {
        'id': 'gas-line',
        'productId': 'gas',
        'unitPrice': 120.0,
        'deferredContainerQuantity': 1,
        'productName': 'GAS 13KG',
        'mode': 'exchange',
        'quantity': 2,
        'instruction':
            'Entregar 2 cheios; recolher 1 vazio; 1 para devolução posterior.',
      },
      {
        'id': 'water-line',
        'productId': 'water',
        'unitPrice': 45.0,
        'deferredContainerQuantity': 0,
        'productName': 'AGUA 20L',
        'mode': 'empty_container',
        'quantity': 1,
        'instruction': 'Entregar 1 vazio, sem recolher outro recipiente.',
      },
    ],
  };
  Future<void> prepare(DriverSession session, FakeGateway gateway) async {
    await session.signIn('41900000001', 'test-only');
    final pending = session.selectCompany(a);
    gateway.pending['a']!.complete(
      CompanyAccess(
        CompanyScope(
          companyId: 'a',
          allBranches: true,
          branchIds: [],
          permissions: ['units.read', 'shifts.operate'],
        ),
        access('a').branches,
      ),
    );
    await pending;
    await session.selectBranch(session.access!.branches.single);
  }

  test('Lost opening response reuses the same operation ID, and closing stays active after reload', () async {
    final gateway = FakeGateway();
    final session = DriverSession(gateway);
    await prepare(session, gateway);
    gateway.failNextOpen = true;
    await session.openShift(session.operation!.vehicles.single);
    expect(session.error, 'Sem resposta');
    await session.openShift(session.operation!.vehicles.single);
    expect(gateway.openIds, hasLength(2));
    expect(gateway.openIds[0], gateway.openIds[1]);
    await session.requestClose();
    expect(session.operation!.shift!.status, 'closing');
    session.changeBranch();
    await session.selectBranch(session.access!.branches.single);
    expect(session.operation!.shift!.status, 'closing');
    expect(session.operation!.vehicles, isEmpty);
    session.signOut();
    expect(gateway.operation.shift!.status, 'closing');
    expect(session.operation, isNull);
    session.dispose();
  });

  test('A late operation response after logout cannot restore another account data', () async {
    final gateway = FakeGateway();
    final session = DriverSession(gateway);
    await prepare(session, gateway);
    gateway.pendingOperation = Completer<OperationAccess>();
    final loading = session.refreshOperation();
    session.signOut();
    gateway.pendingOperation!.complete(gateway.operation);
    await loading;
    expect(session.person, isNull);
    expect(session.operation, isNull);
    expect(session.busy, isFalse);
    session.dispose();
  });

  test(
    'An active shift in another company prevents opening through the app',
    () async {
      final gateway = FakeGateway()
        ..operation = const OperationAccess(
          ActiveShift('s', 'b', 'b-1'),
          null,
          [],
        );
      final session = DriverSession(gateway);
      await prepare(session, gateway);
      await session.openShift(const ShiftVehicle('v', 'MOTO', 'ABC1D23'));
      expect(gateway.openIds, isEmpty);
      expect(session.operation!.active!.companyId, 'b');
      session.dispose();
    },
  );

  test('Operation API uses the selected company and preserves the opening request ID', () async {
    final shift = {
      'id': 's',
      'unitId': 'a-1',
      'unitName': 'FILIAL',
      'vehicleName': 'MOTO',
      'vehiclePlate': 'ABC1D23',
      'status': 'open',
      'openedAt': '2026-11-26T15:00:00Z',
      'version': 1,
    };
    final transport = FakeTransport([
      const JsonReply(200, null),
      const JsonReply(200, [
        {'id': 'v', 'name': 'MOTO', 'plate': 'ABC1D23'},
      ]),
      JsonReply(200, shift),
    ]);
    final api = DriverApi(transport);
    expect((await api.loadOperation('a', 'a-1')).vehicles.single.id, 'v');
    await api.openShift('a', 'a-1', 'v', 'stable-id');
    expect(transport.calls.last.path, '/api/v1/tenants/a/shifts');
    expect(transport.calls.last.body!['operationId'], 'stable-id');
    expect(
      transport.calls[1].path,
      '/api/v1/tenants/a/shifts/vehicles?unitId=a-1',
    );
  });

  testWidgets(
    'Driver opens and requests closing, with explicit cancel and small screen scrolling',
    (tester) async {
      tester.view.physicalSize = const Size(360, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = FakeGateway();
      final session = DriverSession(gateway);
      await prepare(session, gateway);
      await tester.pumpWidget(DriverApp(session: session));
      await tester.ensureVisible(find.byType(DropdownButtonFormField<String>));
      await tester.pumpAndSettle();
      await tester.tap(find.byType(DropdownButtonFormField<String>));
      await tester.pumpAndSettle();
      await tester.tap(find.text('MOTO AZUL · ABC1D23').last);
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Abrir Turno'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Abrir Turno'));
      await tester.pumpAndSettle();
      expect(find.text('Turno Aberto'), findsOneWidget);
      await tester.ensureVisible(find.text('Solicitar Fechamento'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Solicitar Fechamento'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Cancelar'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Cancelar'));
      await tester.pumpAndSettle();
      expect(session.operation!.shift!.status, 'open');
      await tester.scrollUntilVisible(
        find.byType(ShiftPanel),
        -250,
        scrollable: find.byType(Scrollable).first,
      );
      await tester.ensureVisible(find.text('Solicitar Fechamento'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Solicitar Fechamento'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Confirmar Solicitação'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Confirmar Solicitação'));
      await tester.pumpAndSettle();
      expect(find.text('Aguardando Conferência'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
  test(
    'Cargo API reads only the current shift in the selected company',
    () async {
      final transport = FakeTransport([
        const JsonReply(200, {'id': 's', 'tenantId': 'a', 'unitId': 'a-1'}),
        const JsonReply(200, {
          'id': 's',
          'unitId': 'a-1',
          'unitName': 'FILIAL',
          'vehicleName': 'MOTO',
          'vehiclePlate': 'ABC1D23',
          'status': 'open',
          'openedAt': '2026-11-27T15:00:00Z',
          'version': 2,
        }),
        const JsonReply(200, {
          'balances': [
            {
              'productId': 'p',
              'name': 'AGUA 20L',
              'fullQuantity': 10,
              'emptyQuantity': 2,
            },
          ],
        }),
        const JsonReply(200, {'items': [], 'total': 0, 'page': 1}),
      ]);
      final operation = await DriverApi(transport).loadOperation('a', 'a-1');
      expect(operation.cargo.single.name, 'AGUA 20L');
      expect(operation.cargo.single.full, 10);
      expect(operation.cargo.single.empty, 2);
      expect(transport.calls[2].path, '/api/v1/tenants/a/shifts/s/cargo');
      expect(
        transport.calls.last.path,
        '/api/v1/tenants/a/shifts/s/orders?page=1&status=active',
      );
      final other = FakeTransport([
        const JsonReply(200, {'id': 's', 'tenantId': 'b', 'unitId': 'b-1'}),
      ]);
      expect((await DriverApi(other).loadOperation('a', 'a-1')).cargo, isEmpty);
      expect(other.calls, hasLength(1));
      final otherBranch = FakeTransport([
        const JsonReply(200, {'id': 's', 'tenantId': 'a', 'unitId': 'a-2'}),
      ]);
      final unavailable = await DriverApi(otherBranch)
          .loadOperation('a', 'a-1');
      expect(unavailable.shift, isNull);
      expect(unavailable.orders, isEmpty);
      expect(unavailable.cargo, isEmpty);
      expect(otherBranch.calls, hasLength(1));
    },
  );
  testWidgets(
    'Current cargo is visible and closing keeps the same quantities',
    (tester) async {
      final gateway = FakeGateway();
      final session = DriverSession(gateway);
      await prepare(session, gateway);
      await session.openShift(const ShiftVehicle('v', 'MOTO AZUL', 'ABC1D23'));
      gateway.operation = OperationAccess(
        gateway.operation.active,
        gateway.operation.shift,
        [],
        cargo: const [CargoBalance('p', 'AGUA 20L', 10, 2)],
      );
      await session.refreshOperation();
      await tester.pumpWidget(DriverApp(session: session));
      await tester.ensureVisible(find.text('Minha Carga'));
      await tester.pumpAndSettle();
      expect(find.text('AGUA 20L'), findsOneWidget);
      expect(find.text('10 cheios · 2 vazios'), findsOneWidget);
      await session.requestClose();
      await tester.pumpAndSettle();
      expect(session.operation!.cargo.single.full, 10);
      expect(session.operation!.cargo.single.empty, 2);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
  test(
    'Assigned orders use the authenticated shift and requested page',
    () async {
      final transport = FakeTransport([
        const JsonReply(200, {'id': 's', 'tenantId': 'a', 'unitId': 'a-1'}),
        const JsonReply(200, {
          'id': 's',
          'unitId': 'a-1',
          'unitName': 'FILIAL',
          'vehicleName': 'MOTO',
          'vehiclePlate': 'ABC1D23',
          'status': 'open',
          'openedAt': '2026-11-27T15:00:00Z',
          'version': 3,
        }),
        const JsonReply(200, {'balances': []}),
        JsonReply(200, {
          'items': [assignedOrder],
          'total': 21,
          'page': 2,
        }),
      ]);
      final operation = await DriverApi(transport)
          .loadOperation('a', 'a-1', ordersPage: 2);
      expect(
        transport.calls.last.path,
        '/api/v1/tenants/a/shifts/s/orders?page=2&status=active',
      );
      expect(operation.ordersTotal, 21);
      expect(operation.ordersPage, 2);
      expect(operation.orders.single.payment, 'Pagamento posterior · Pix');
      expect(operation.orders.single.address, contains('PORTAO AZUL'));
      expect(operation.orders.single.items[0], contains('Carga'));
      expect(operation.orders.single.items[1], contains('Somente Recipiente'));
      expect(operation.orders.single.dispatchId, 'trip-1');
      expect(operation.orders.single.allowContainerReturnLater, isTrue);
      expect(
        operation.orders.single.deferredLimit(
          operation.orders.single.lines.first,
        ),
        2,
      );
      expect(operation.orders.single.pendingCargo.single.quantity, '1 vazio');
      expect(
        DriverOrder.fromJson({...assignedOrder, 'assignment': null})
            .pendingCargo,
        isEmpty,
      );
    },
  );
  testWidgets(
    'Assigned order details show address money and collection instructions with explicit close',
    (tester) async {
      tester.view.physicalSize = const Size(360, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = FakeGateway();
      final session = DriverSession(gateway);
      await prepare(session, gateway);
      await session.openShift(const ShiftVehicle('v', 'MOTO AZUL', 'ABC1D23'));
      gateway.operation = OperationAccess(
        gateway.operation.active,
        gateway.operation.shift,
        [],
        orders: [DriverOrder.fromJson(assignedOrder)],
        ordersTotal: 1,
      );
      await session.refreshOperation();
      await tester.pumpWidget(DriverApp(session: session));
      await tester.scrollUntilVisible(find.text('#000001'), 300);
      await tester.pumpAndSettle();
      await tester.tap(find.text('#000001'));
      await tester.pumpAndSettle();
      expect(find.text('Pedido #000001'), findsOneWidget);
      expect(
        find.descendant(
          of: find.byType(OrderDetailsPage),
          matching: find.text(
            '1 × AGUA 20L - Somente Recipiente',
            findRichText: true,
          ),
        ),
        findsNWidgets(2),
      );
      expect(find.text('Vazios previstos para recolher: 1'), findsOneWidget);
      expect(
        find.descendant(
          of: find.byKey(const Key('order-details-total')),
          matching: find.text('R\$ 1.200,50'),
        ),
        findsOneWidget,
      );
      await tester.tapAt(const Offset(2, 2));
      await tester.pumpAndSettle();
      expect(find.text('Pedido #000001'), findsOneWidget);
      await tester.tap(find.text('Cancelar'));
      await tester.pumpAndSettle();
      expect(find.text('Pedido #000001'), findsNothing);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
  test(
    'Login uses CSRF and bearer; filters branches and removes bearer on logout',
    () async {
      final transport = FakeTransport([
        const JsonReply(200, {'token': 'csrf-test'}),
        const JsonReply(200, {
          'accessToken': 'test-token',
          'refreshToken': 'refresh-test',
          'expiresIn': 3600,
        }),
        const JsonReply(200, {
          'id': 'p',
          'name': 'TESTE',
          'phoneNumber': '41900000001',
          'isPlatformAdmin': false,
          'tenants': [
            {'id': 'a', 'name': 'A', 'isActive': true},
          ],
        }),
        const JsonReply(200, {
          'tenantId': 'a',
          'allUnits': false,
          'unitIds': ['a-1'],
          'permissions': ['units.read'],
        }),
        const JsonReply(200, [
          {
            'id': 'a-1',
            'name': 'AUTORIZADA',
            'address': 'RUA',
            'isActive': true,
          },
          {'id': 'a-2', 'name': 'OUTRA', 'address': 'RUA', 'isActive': true},
          {'id': 'a-3', 'name': 'INATIVA', 'address': 'RUA', 'isActive': false},
        ]),
        const JsonReply(401, null),
      ]);
      final api = DriverApi(transport);
      await api.signIn('(41) 90000-0001', 'test-only');
      expect(
        transport.calls[1].path,
        '/api/v1/auth/company-login?useCookies=false',
      );
      expect(transport.calls[1].headers['X-CSRF-TOKEN'], 'csrf-test');
      expect(transport.calls[2].headers['Authorization'], 'Bearer test-token');
      expect((await api.loadCompany('a')).branches.single.id, 'a-1');
      api.clearSession();
      await expectLater(
        api.loadCompany('a'),
        throwsA(isA<ApiFailure>().having((f) => f.status, 'status', 401)),
      );
      expect(
        transport.calls.last.headers.containsKey('Authorization'),
        isFalse,
      );
    },
  );

  test(
    'Rate limit has a useful message and server internals are not exposed',
    () async {
      final api = DriverApi(
        FakeTransport([
          const JsonReply(429, {'detail': 'private internal detail'}),
        ]),
      );
      await expectLater(
        api.signIn('41900000001', 'test-only'),
        throwsA(
          isA<ApiFailure>().having(
            (e) => e.message,
            'message',
            contains('Aguarde um minuto'),
          ),
        ),
      );
    },
  );

  test(
    'Logout prevents a delayed company response from restoring access',
    () async {
      final gateway = FakeGateway();
      final session = DriverSession(gateway);
      await session.signIn('41900000001', 'test-only');
      final pending = session.selectCompany(a);
      session.signOut();
      gateway.pending['a']!.complete(access('a'));
      await pending;
      expect(session.person, isNull);
      expect(session.company, isNull);
      expect(session.access, isNull);
      expect(session.busy, isFalse);
      expect(gateway.cleared, 1);
      session.dispose();
    },
  );

  test(
    'Changing companies discards the old branch and delayed previous responses',
    () async {
      final gateway = FakeGateway();
      final session = DriverSession(gateway);
      await session.signIn('41900000001', 'test-only');
      final first = session.selectCompany(a);
      session.changeCompany();
      final second = session.selectCompany(b);
      gateway.pending['b']!.complete(access('b'));
      await second;
      session.selectBranch(session.access!.branches.single);
      gateway.pending['a']!.complete(access('a'));
      await first;
      expect(session.company!.id, 'b');
      expect(session.branch!.id, 'b-1');
      session.changeCompany();
      expect(session.access, isNull);
      expect(session.branch, isNull);
      session.dispose();
    },
  );

  test('A returned context must match the requested company', () async {
    final api = DriverApi(
      FakeTransport([
        const JsonReply(200, {
          'tenantId': 'b',
          'allUnits': true,
          'unitIds': [],
          'permissions': [],
        }),
      ]),
    );
    await expectLater(api.loadCompany('a'), throwsA(isA<ApiFailure>()));
  });

  test('Transport refuses plain HTTP', () {
    final client = HttpClient();
    expect(
      () => IoJsonTransport(Uri.parse('http://localhost:7241'), client),
      throwsArgumentError,
    );
    client.close(force: true);
  });

  testWidgets(
    'Small screen scrolls, validates phone and opens real account selection state',
    (tester) async {
      tester.view.physicalSize = const Size(320, 640);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = FakeGateway();
      final session = DriverSession(gateway);
      await tester.pumpWidget(DriverApp(session: session));
      await tester.ensureVisible(find.text('Entrar'));
      await tester.tap(find.text('Entrar'));
      await tester.pumpAndSettle();
      expect(gateway.logins, 0);
      expect(find.text('Informe um celular válido com DDD.'), findsOneWidget);
      await tester.enterText(find.byKey(const Key('phone')), '41900000001');
      await tester.enterText(find.byKey(const Key('password')), 'test-only');
      await tester.ensureVisible(find.text('Entrar'));
      await tester.tap(find.text('Entrar'));
      await tester.pumpAndSettle();
      expect(find.text('Escolha a Empresa'), findsOneWidget);
      expect(find.text('EMPRESA A'), findsOneWidget);
      expect(find.text('EMPRESA B'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.tap(find.byTooltip('Sair da Conta'));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('password')), findsOneWidget);
      expect(
        tester
            .widget<TextFormField>(find.byKey(const Key('password')))
            .controller!
            .text,
        isEmpty,
      );
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
}
