import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/data/delivery_store.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/delivery_dialog.dart';
import 'package:onentrega_driver/session.dart';
import 'package:onentrega_driver/order_details_page.dart';
import 'package:onentrega_driver/trip_delivery_comparison.dart';

import 'access_test.dart' as fixtures;

class LocalMemory implements DeliveryStore {
  final values = <String, String>{};
  bool fail = false;
  @override
  Future<Json?> read(String userId) async =>
      values[userId] == null ? null : jsonDecode(values[userId]!) as Json;
  @override
  Future<void> write(String userId, Json state) async {
    if (fail) throw StateError('Disk unavailable');
    values[userId] = jsonEncode(state);
  }
}

const order = DriverOrder(
  'order',
  1,
  'CLIENTE',
  '41900000002',
  'RUA TESTE, 10',
  'Pagamento posterior · Pix',
  240,
  ['2 × GAS · Carga'],
  null,
  dispatchId: 'trip',
  dispatchNumber: 1,
  allowPayLater: true,
  lines: [DeliveryLine('line', 'gas', 'GAS', 'exchange', 2, 1, 12000)],
  deliveryProgress: OrderDeliveryProgress(2, 0, [
    DeliveryPendingItem('line', 'gas', 'GAS', 'exchange', 2),
  ]),
);

class DeliveryGateway extends fixtures.FakeGateway {
  DeliveryGateway({int cargoFull = 10}) {
    operation = OperationAccess(
      const ActiveShift('shift', 'a', 'a-1'),
      OperationalShift(
        id: 'shift',
        branchId: 'a-1',
        branchName: 'FILIAL',
        vehicleName: 'MOTO',
        vehiclePlate: 'ABC1D23',
        status: 'open',
        openedAt: DateTime.utc(2026, 11, 28),
        version: 1,
      ),
      [],
      cargo: [
        CargoBalance(
          'gas',
          'GAS',
          cargoFull,
          5,
          reservedFull: 2.clamp(0, cargoFull),
        ),
      ],
      orders: const [order],
      ordersTotal: 1,
    );
  }
  bool online = true, loseResponse = false, reject = false;
  String identity = 'p';
  final applied = <String, Json>{};
  final attempted = <Json>[];
  @override
  String get sessionUserId => identity;
  @override
  bool get hasRememberedSession => true;
  Person get current => identity == 'p'
      ? fixtures.person
      : Person(
          id: identity,
          name: 'OUTRA PESSOA',
          phone: '41900000003',
          companies: const [fixtures.b],
        );
  @override
  Future<Person> signIn(
    String phone,
    String password, {
    bool remember = false,
  }) async => current;
  @override
  Future<Person?> restoreSession() async {
    if (!online) throw const ApiFailure('Sem conexão', retryable: true);
    return current;
  }

  @override
  Future<CompanyAccess> loadCompany(String id) async {
    if (!online) throw const ApiFailure('Sem conexão', retryable: true);
    return CompanyAccess(
      CompanyScope(
        companyId: id,
        allBranches: false,
        branchIds: ['$id-1'],
        permissions: const ['shifts.operate'],
      ),
      [Branch(id: '$id-1', name: 'FILIAL', address: 'RUA TESTE')],
    );
  }

  @override
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  }) async {
    if (!online) throw const ApiFailure('Sem conexão', retryable: true);
    return operation;
  }

  @override
  Future<Json> sendDelivery(
    String companyId,
    String orderId,
    String dispatchId,
    String kind,
    Json body,
  ) async {
    attempted.add(body);
    if (!online) throw const ApiFailure('Sem conexão', retryable: true);
    if (reject) throw const ApiFailure('Acesso à viagem revogado', status: 404);
    final key = body['operationId'] as String;
    if (applied[key] != null) return applied[key]!;
    final receipt = <String, dynamic>{
      'dispatchId': dispatchId,
      'status': kind == 'start' ? 'in_delivery' : 'delivered',
      'version': (body['expectedVersion'] as int) + 1,
    };
    if (kind == 'complete') {
      final projected = projectDelivery(
        operation,
        DeliveryCommand(
          companyId,
          operation.shift!.branchId,
          'shift',
          orderId,
          dispatchId,
          kind,
          body,
        ),
      );
      receipt['deliveryProgress'] = projected.orders.first.deliveryProgress
          ?.toJson();
      final next = projected.orders
          .where((o) => o.dispatchId == key)
          .firstOrNull;
      if (next != null) {
        receipt['nextTrip'] = {
          'id': key,
          'number': 2,
          'status': 'assigned',
          'version': 1,
          'items': next.lines
              .map(
                (i) => {
                  'id': i.id,
                  'productId': i.productId,
                  'productName': i.name,
                  'mode': i.mode,
                  'quantity': i.quantity,
                  'deferredContainerQuantity': i.deferred,
                  'unitPrice': i.unitCents / 100,
                },
              )
              .toList(),
          'assignment': {
            'pendingCargo': next.pendingCargo
                .map(
                  (p) => {
                    'productId': p.productId,
                    'productName': p.productName,
                    'missingFull': p.full,
                    'missingEmpty': p.empty,
                  },
                )
                .toList(),
          },
        };
      }
    }
    operation = projectDelivery(
      operation,
      DeliveryCommand(
        companyId,
        operation.shift!.branchId,
        'shift',
        orderId,
        dispatchId,
        kind,
        body,
      ),
      receipt: receipt,
    );
    applied[key] = receipt;
    if (loseResponse) {
      loseResponse = false;
      throw const ApiFailure('Resposta perdida', retryable: true);
    }
    return receipt;
  }
}

Future<DriverSession> prepare(
  DeliveryGateway gateway,
  LocalMemory local,
) async {
  final s = DriverSession(gateway, local: local);
  await s.signIn('41900000001', 'test', remember: true);
  await s.selectCompany(fixtures.a);
  await s.selectBranch(s.access!.branches.single);
  return s;
}

Future<void> idle(DriverSession s) async {
  for (var i = 0; i < 100 && s.syncing; i++) {
    await Future<void>.microtask(() {});
  }
  expect(s.syncing, isFalse);
}

DriverOrder pendingOrder() => DriverOrder(
  order.id,
  order.number,
  order.customer,
  order.phone,
  order.address,
  order.payment,
  order.total,
  order.items,
  order.notes,
  dispatchId: order.dispatchId,
  dispatchNumber: order.dispatchNumber,
  allowPayLater: order.allowPayLater,
  lines: order.lines,
  deliveryProgress: order.deliveryProgress,
  pendingCargo: const [OrderCargoPending('GAS', 1, 0)],
);

void replaceOrders(DeliveryGateway gateway, List<DriverOrder> orders) {
  final previous = gateway.operation;
  gateway.operation = OperationAccess(
    previous.active,
    previous.shift,
    previous.vehicles,
    cargo: previous.cargo,
    orders: orders,
    ordersTotal: orders.length,
  );
}

void main() {
  testWidgets(
    'Trip comparison matches outcomes by item and distinguishes partial and zero delivery',
    (tester) async {
      tester.view.physicalSize = const Size(320, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      const completed = DriverOrder(
        'order',
        1,
        'CLIENTE',
        '41900000001',
        'RUA',
        'Pix',
        100,
        [],
        null,
        dispatchStatus: 'delivered',
        lines: [
          DeliveryLine('gas', 'p1', 'GAS', 'exchange', 5, 0, 12000),
          DeliveryLine('agua', 'p2', 'AGUA', 'exchange', 1, 0, 1200),
        ],
        outcomes: [DeliveryOutcome('agua', 0, 0), DeliveryOutcome('gas', 1, 1)],
      );
      await tester.pumpWidget(
        const MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: TripDeliveryComparison(order: completed),
            ),
          ),
        ),
      );
      expect(find.text('5 × GAS - Carga', findRichText: true), findsOneWidget);
      expect(find.text('1 × GAS - Carga', findRichText: true), findsOneWidget);
      expect(find.text('0 × AGUA - Carga', findRichText: true), findsOneWidget);
      expect(find.text('Não Entregue'), findsOneWidget);
      expect(find.text('4 × GAS - Carga', findRichText: true), findsOneWidget);
      expect(
        find.text('1 × AGUA - Carga', findRichText: true),
        findsNWidgets(2),
      );
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'Continuation card shows products still to deliver with full cargo and opens its explicit action',
    (tester) async {
      tester.view.physicalSize = const Size(320, 800);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = DeliveryGateway();
      final session = await prepare(gateway, LocalMemory());
      await session.recordDelivery(order);
      await idle(session);
      await session.recordDelivery(
        session.visibleOperation!.orders.single,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
        ],
        paidCents: 12000,
        paymentMethod: 'pix',
      );
      await idle(session);
      final next = session.visibleOperation!.orders.singleWhere(
        (o) => o.dispatchStatus == 'assigned',
      );
      expect(next.pendingCargo, isEmpty);
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: AssignedOrdersPanel(session: session),
            ),
          ),
        ),
      );
      final card = find.byKey(ValueKey('order-${next.dispatchId}'));
      expect(
        find.descendant(of: card, matching: find.text('Pendência de Entrega')),
        findsOneWidget,
      );
      expect(
        find.descendant(
          of: card,
          matching: find.text('1 × GAS - Carga', findRichText: true),
        ),
        findsNWidgets(2),
      );
      expect(
        find.descendant(
          of: card,
          matching: find.text('1 de 2 unidades entregues · 1 pendentes'),
        ),
        findsOneWidget,
      );
      final action = find.descendant(
        of: card,
        matching: find.widgetWithText(FilledButton, 'Iniciar Continuação'),
      );
      await tester.ensureVisible(action);
      await tester.tap(action);
      await tester.pumpAndSettle();
      expect(find.byType(DeliveryDialog), findsOneWidget);
      expect(session.commands, isEmpty);
      await tester.tap(find.text('Cancelar'));
      await tester.pumpAndSettle();
      expect(next.dispatchStatus, 'assigned');
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );

  testWidgets(
    'Active shift starts compact with orders and expands without losing its operation',
    (tester) async {
      tester.view.physicalSize = const Size(320, 800);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final session = await prepare(DeliveryGateway(), LocalMemory());
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(child: ShiftPanel(session: session)),
          ),
        ),
      );
      expect(find.text('Turno Aberto'), findsOneWidget);
      expect(find.text('MOTO · ABC1D23'), findsOneWidget);
      expect(find.text('Minha Carga'), findsNothing);
      expect(find.text('Solicitar Fechamento'), findsNothing);
      await tester.tap(find.byTooltip('Expandir Turno'));
      await tester.pumpAndSettle();
      expect(find.text('Minha Carga'), findsOneWidget);
      expect(find.text('Solicitar Fechamento'), findsOneWidget);
      await tester.tap(find.byTooltip('Recolher Turno'));
      await tester.pumpAndSettle();
      expect(find.text('Minha Carga'), findsNothing);
      expect(find.byTooltip('Expandir Turno'), findsOneWidget);
      expect(session.visibleOperation!.shift!.id, 'shift');
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );

  test('A trip with missing cargo starts and confirms only available quantities, keeping the remaining trip', () async {
    final gateway = DeliveryGateway(cargoFull: 1);
    replaceOrders(gateway, [pendingOrder()]);
    final session = await prepare(gateway, LocalMemory());
    expect(session.deliveryBlocker(pendingOrder()), isNull);
    expect(await session.recordDelivery(pendingOrder()), isTrue);
    await idle(session);
    final active = session.visibleOperation!.orders.single;
    expect(
      await session.recordDelivery(
        active,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 2,
            'collectedQuantity': 1,
          },
        ],
        paidCents: 24000,
        paymentMethod: 'pix',
      ),
      isFalse,
    );
    expect(session.error, contains('quantidades disponíveis'));
    expect(
      await session.recordDelivery(
        active,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
        ],
        paidCents: 12000,
        paymentMethod: 'pix',
      ),
      isTrue,
    );
    await idle(session);
    expect(session.visibleOperation!.orders, hasLength(2));
    expect(
      session.visibleOperation!.orders
          .where((o) => o.dispatchStatus == 'assigned')
          .single
          .lines
          .single
          .quantity,
      1,
    );
    expect(session.commands, isEmpty);
    expect(gateway.applied, hasLength(2));
    session.dispose();
  });
  testWidgets(
    'Cargo warning precedes trip items and confirmation unlocks only after refreshing without shortage',
    (tester) async {
      tester.view.physicalSize = const Size(375, 950);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = DeliveryGateway();
      replaceOrders(gateway, [pendingOrder()]);
      final session = await prepare(gateway, LocalMemory());
      expect(await session.recordDelivery(pendingOrder()), isTrue);
      await idle(session);
      final pending = session.visibleOperation!.orders.single;
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: ListenableBuilder(
                listenable: session,
                builder: (_, _) => AssignedOrdersPanel(session: session),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Pend. de Carga'), findsOneWidget);
      expect(find.byKey(const Key('order-cargo-pending')), findsOneWidget);
      expect(
        tester.getTopLeft(find.text('Pendência de Carga')).dy,
        lessThan(tester.getTopLeft(find.text('Nesta Viagem')).dy),
      );
      expect(
        tester
            .widget<FilledButton>(
              find.widgetWithText(FilledButton, 'Confirmar Entrega'),
            )
            .onPressed,
        isNull,
      );
      await tester.ensureVisible(find.text('Ver Detalhes'));
      await tester.tap(find.text('Ver Detalhes'));
      await tester.pumpAndSettle();
      final page = find.byType(OrderDetailsPage);
      final confirmation = find.descendant(
        of: page,
        matching: find.widgetWithText(FilledButton, 'Confirmar Entrega'),
      );
      expect(tester.widget<FilledButton>(confirmation).onPressed, isNull);
      expect(
        find.descendant(of: page, matching: find.text('Pendência de Carga')),
        findsOneWidget,
      );
      final reloaded = DriverOrder(
        order.id,
        order.number,
        order.customer,
        order.phone,
        order.address,
        order.payment,
        order.total,
        order.items,
        order.notes,
        dispatchId: pending.dispatchId,
        dispatchNumber: pending.dispatchNumber,
        dispatchStatus: pending.dispatchStatus,
        dispatchVersion: pending.dispatchVersion,
        allowPayLater: order.allowPayLater,
        lines: order.lines,
        deliveryProgress: order.deliveryProgress,
      );
      replaceOrders(gateway, [reloaded]);
      await tester.tap(find.byTooltip('Atualizar Carga'));
      await tester.pumpAndSettle();
      expect(tester.widget<FilledButton>(confirmation).onPressed, isNotNull);
      expect(
        find.descendant(of: page, matching: find.text('Pendência de Carga')),
        findsNothing,
      );
      await tester.ensureVisible(confirmation);
      await tester.tap(confirmation);
      await tester.pumpAndSettle();
      expect(find.byType(DeliveryDialog), findsOneWidget);
      replaceOrders(gateway, [pending]);
      await session.refreshOperation();
      await tester.pumpAndSettle();
      expect(
        tester
            .widget<FilledButton>(
              find.widgetWithText(FilledButton, 'Registrar Entrega'),
            )
            .onPressed,
        isNull,
      );
      expect(session.commands, isEmpty);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
  testWidgets(
    'Trip details allow starting with missing cargo and refresh without closing',
    (tester) async {
      tester.view.physicalSize = const Size(320, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = DeliveryGateway(cargoFull: 1);
      replaceOrders(gateway, [pendingOrder()]);
      final session = await prepare(gateway, LocalMemory());
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: AssignedOrdersPanel(session: session),
            ),
          ),
        ),
      );
      await tester.tap(find.textContaining('#000001'));
      await tester.pumpAndSettle();
      expect(
        find.descendant(
          of: find.byType(OrderDetailsPage),
          matching: find.text('1 × GAS - Carga', findRichText: true),
        ),
        findsOneWidget,
      );
      expect(
        find.textContaining('Você pode iniciar a viagem.'),
        findsOneWidget,
      );
      expect(find.byKey(const Key('delivery-blocker')), findsNothing);
      final start = find.descendant(
        of: find.byType(OrderDetailsPage),
        matching: find.widgetWithText(FilledButton, 'Iniciar Entrega'),
      );
      expect(tester.widget<FilledButton>(start).onPressed, isNotNull);
      await tester.tapAt(const Offset(1, 1));
      await tester.pumpAndSettle();
      expect(find.byType(OrderDetailsPage), findsOneWidget);
      replaceOrders(gateway, [order]);
      await tester.ensureVisible(find.byTooltip('Atualizar Carga'));
      await tester.tap(find.byTooltip('Atualizar Carga'));
      await tester.pumpAndSettle();
      expect(find.byType(OrderDetailsPage), findsOneWidget);
      expect(find.byKey(const Key('delivery-blocker')), findsNothing);
      expect(
        find.descendant(
          of: find.byType(OrderDetailsPage),
          matching: find.text('1 × GAS - Carga', findRichText: true),
        ),
        findsNothing,
      );
      expect(tester.widget<FilledButton>(start).onPressed, isNotNull);
      await tester.ensureVisible(start);
      await tester.tap(start);
      await tester.pumpAndSettle();
      expect(find.byType(DeliveryDialog), findsOneWidget);
      expect(session.commands, isEmpty);
      await tester.tap(find.text('Cancelar').last);
      await tester.pumpAndSettle();
      replaceOrders(gateway, []);
      await tester.tap(find.byTooltip('Atualizar Carga'));
      await tester.pumpAndSettle();
      expect(find.text('Viagem Indisponível'), findsOneWidget);
      expect(
        find.descendant(
          of: find.byType(OrderDetailsPage),
          matching: find.text(order.customer),
        ),
        findsNothing,
      );
      expect(
        find.descendant(
          of: find.byType(OrderDetailsPage),
          matching: find.text('Iniciar Entrega'),
        ),
        findsNothing,
      );
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
  testWidgets(
    'A rejected record explains the disabled action and can be retried in details',
    (tester) async {
      final gateway = DeliveryGateway()..reject = true;
      final session = await prepare(gateway, LocalMemory());
      await session.recordDelivery(order);
      await idle(session);
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: AssignedOrdersPanel(session: session),
            ),
          ),
        ),
      );
      await tester.tap(find.textContaining('#000001'));
      await tester.pumpAndSettle();
      expect(
        tester
            .widget<Text>(
              find.descendant(
                of: find.byKey(const Key('delivery-blocker')),
                matching: find.byType(Text),
              ),
            )
            .data,
        contains('registro pendente de conferência'),
      );
      expect(find.text('Acesso à viagem revogado'), findsOneWidget);
      final confirm = find.descendant(
        of: find.byType(OrderDetailsPage),
        matching: find.widgetWithText(FilledButton, 'Confirmar Entrega'),
      );
      expect(tester.widget<FilledButton>(confirm).onPressed, isNull);
      gateway.reject = false;
      await tester.ensureVisible(find.byTooltip('Sincronizar Registros'));
      await tester.tap(find.byTooltip('Sincronizar Registros'));
      await tester.pumpAndSettle();
      expect(session.commands, isEmpty);
      expect(find.byKey(const Key('delivery-blocker')), findsNothing);
      expect(tester.widget<FilledButton>(confirm).onPressed, isNotNull);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
  test('Offline start and completion survive restart; response loss replays the same operation exactly once', () async {
    final g = DeliveryGateway(), local = LocalMemory();
    var s = await prepare(g, local);
    g.online = false;
    expect(await s.recordDelivery(order), isTrue);
    await idle(s);
    expect(s.commands, hasLength(1));
    expect(s.visibleOperation!.orders.single.dispatchStatus, 'in_delivery');
    final active = s.visibleOperation!.orders.single;
    expect(
      await s.recordDelivery(
        active,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 2,
            'collectedQuantity': 1,
          },
        ],
        paidCents: 10000,
        paymentMethod: 'pix',
      ),
      isTrue,
    );
    await idle(s);
    expect(s.commands, hasLength(2));
    expect(s.visibleOperation!.cargo.single.full, 8);
    expect(s.visibleOperation!.cargo.single.empty, 6);
    s.dispose();
    s = DriverSession(g, local: local);
    await s.restoreSavedAccess();
    await idle(s);
    expect(s.offline, isTrue);
    expect(s.person!.id, 'p');
    expect(s.branch!.id, 'a-1');
    expect(s.commands, hasLength(2));
    expect(s.visibleOperation!.cargo.single.full, 8);
    final id = s.commands.first.body['operationId'];
    g.online = true;
    g.loseResponse = true;
    await s.syncDeliveries(retry: true);
    expect(s.commands, hasLength(2));
    expect(g.applied, hasLength(1));
    await s.syncDeliveries(retry: true);
    expect(s.commands, isEmpty);
    expect(g.applied, hasLength(2));
    expect(
      g.attempted.where((r) => r['operationId'] == id).length,
      greaterThanOrEqualTo(2),
    );
    expect(s.operation!.orders.single.dispatchStatus, 'delivered');
    expect(s.operation!.orders.single.paidCents, 10000);
    expect(s.visibleOperation!.cargo.single.full, 8);
    expect(s.visibleOperation!.cargo.single.empty, 6);
    expect((await local.read('p'))!['commands'], isEmpty);
    s.dispose();
  });
  test('Offline partial delivery preserves its continuation and cannot manufacture cargo after restart', () async {
    final gateway = DeliveryGateway(cargoFull: 1), local = LocalMemory();
    replaceOrders(gateway, [pendingOrder()]);
    var session = await prepare(gateway, local);
    gateway.online = false;
    await session.recordDelivery(pendingOrder());
    await idle(session);
    await session.recordDelivery(
      session.visibleOperation!.orders.single,
      items: [
        {'orderItemId': 'line', 'deliveredQuantity': 1, 'collectedQuantity': 1},
      ],
      paidCents: 12000,
      paymentMethod: 'pix',
    );
    await idle(session);
    final nextId = session.commands.last.body['operationId'];
    expect(
      session.visibleOperation!.orders
          .singleWhere((o) => o.dispatchId == nextId)
          .pendingCargo
          .single
          .full,
      1,
    );
    session.dispose();
    session = DriverSession(gateway, local: local);
    await session.restoreSavedAccess();
    await idle(session);
    final next = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchId == nextId,
    );
    final completedTrip = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchStatus == 'delivered',
    );
    expect(completedTrip.outcomes.single.delivered, 1);
    expect(completedTrip.outcomes.single.collected, 1);
    expect(next.lines.single.quantity, 1);
    expect(next.deliveryProgress!.delivered, 1);
    expect(next.deliveryProgress!.pending, 1);
    expect(next.isContinuation, isTrue);
    expect(session.commands, hasLength(2));
    expect(session.visibleOperation!.cargo.single.full, 0);
    expect(session.deliveryCapacity(next)['gas']!.full, 0);
    gateway.online = true;
    gateway.loseResponse = true;
    await session.syncDeliveries(retry: true);
    await session.syncDeliveries(retry: true);
    expect(session.commands, isEmpty);
    expect(gateway.applied, hasLength(2));
    expect(
      session.operation!.orders.where((o) => o.dispatchStatus == 'assigned'),
      hasLength(1),
    );
    session.dispose();
  });
  test('A driver can record two partial trips offline using the remaining physical cargo', () async {
    final gateway = DeliveryGateway(), local = LocalMemory();
    final session = await prepare(gateway, local);
    gateway.online = false;
    await session.recordDelivery(order);
    await idle(session);
    await session.recordDelivery(
      session.visibleOperation!.orders.single,
      items: [
        {'orderItemId': 'line', 'deliveredQuantity': 1, 'collectedQuantity': 1},
      ],
      paidCents: 12000,
      paymentMethod: 'pix',
    );
    await idle(session);
    var next = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchStatus == 'assigned',
    );
    expect(next.pendingCargo, isEmpty);
    expect(session.deliveryCapacity(next)['gas']!.full, 1);
    await session.recordDelivery(next);
    await idle(session);
    next = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchStatus == 'in_delivery',
    );
    await session.recordDelivery(
      next,
      items: [
        {'orderItemId': 'line', 'deliveredQuantity': 1, 'collectedQuantity': 1},
      ],
      paidCents: 12000,
      paymentMethod: 'cash',
    );
    await idle(session);
    expect(session.commands, hasLength(4));
    expect(
      session.visibleOperation!.orders.every(
        (o) =>
            o.deliveryProgress!.pending == 0 &&
            o.deliveryProgress!.pendingItems.isEmpty,
      ),
      isTrue,
    );
    expect(session.visibleOperation!.cargo.single.full, 8);
    expect(
      session.visibleOperation!.orders.every(
        (o) => o.dispatchStatus == 'delivered',
      ),
      isTrue,
    );
    gateway.online = true;
    await session.syncDeliveries(retry: true);
    expect(session.commands, isEmpty);
    expect(gateway.applied, hasLength(4));
    expect(session.operation!.orders, hasLength(2));
    session.dispose();
  });
  test('Failed local write cannot claim success or send a delivery', () async {
    final g = DeliveryGateway(), local = LocalMemory();
    final s = await prepare(g, local);
    local.fail = true;
    expect(await s.recordDelivery(order), isFalse);
    expect(s.commands, isEmpty);
    expect(g.attempted, isEmpty);
    expect(s.operation!.orders.single.dispatchStatus, 'assigned');
    s.dispose();
  });
  test('Logout preserves pending records but another identity cannot read or transmit them', () async {
    final g = DeliveryGateway(), local = LocalMemory();
    final s = await prepare(g, local);
    g.online = false;
    await s.recordDelivery(order);
    await idle(s);
    await s.signOut();
    expect(s.commands, isEmpty);
    expect((await local.read('p'))!['commands'], hasLength(1));
    g.identity = 'other';
    g.online = true;
    await s.signIn('41900000003', 'test');
    expect(s.person!.id, 'other');
    expect(s.operation, isNull);
    expect(s.commands, isEmpty);
    await s.syncDeliveries();
    expect(g.applied, isEmpty);
    s.dispose();
  });
  test(
    'Revoked trip remains saved for review and is not retried by the timer',
    () async {
      final g = DeliveryGateway()..reject = true, local = LocalMemory();
      final s = await prepare(g, local);
      await s.recordDelivery(order);
      await idle(s);
      expect(s.commands.single.failure, isNotNull);
      final count = g.attempted.length;
      await s.syncDeliveries();
      expect(g.attempted, hasLength(count));
      expect((await local.read('p'))!['commands'], hasLength(1));
      s.changeCompany();
      expect(s.company!.id, 'a');
      expect(s.error, contains('Sincronize'));
      s.dispose();
    },
  );
  test(
    'Brazilian money parsing preserves cents and rejects excess precision',
    () {
      expect(parseCents('1.200,50'), 120050);
      expect(parseCents('120'), 12000);
      expect(parseCents('120,1'), 12010);
      expect(parseCents('1,234'), isNull);
      expect(parseCents('-1,00'), isNull);
      expect(centsText(120050), 'R\$ 1.200,50');
    },
  );
  testWidgets(
    'Confirmation dialog fits a small screen, validates money and only closes explicitly',
    (tester) async {
      tester.view.physicalSize = const Size(320, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final g = DeliveryGateway(), local = LocalMemory();
      final s = await prepare(g, local);
      g.online = false;
      await s.recordDelivery(order);
      await idle(s);
      await tester.pumpWidget(
        MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: TextButton(
                onPressed: () => showDialog<bool>(
                  context: context,
                  barrierDismissible: false,
                  builder: (_) => DeliveryDialog(
                    session: s,
                    order: s.visibleOperation!.orders.single,
                  ),
                ),
                child: const Text('Abrir'),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.text('Abrir'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byKey(const Key('delivery-paid')), '1,234');
      await tester.ensureVisible(find.text('Registrar Entrega'));
      await tester.tap(find.text('Registrar Entrega'));
      await tester.pumpAndSettle();
      expect(
        find.text('Use o padrão 120,00, com até duas casas decimais.'),
        findsOneWidget,
      );
      expect(s.commands, hasLength(1));
      await tester.enterText(find.byKey(const Key('delivery-paid')), '100,00');
      final method = find.byType(DropdownButtonFormField<String>);
      await tester.ensureVisible(method);
      await tester.tap(method);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Pix').last);
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Registrar Entrega'));
      await tester.tap(find.text('Registrar Entrega'));
      await tester.pumpAndSettle();
      expect(s.commands, hasLength(2));
      expect(find.text('Confirmar Entrega'), findsNothing);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      s.dispose();
    },
  );
  for (final allowPayLater in [true, false]) {
    testWidgets(
      'Selecting not received clears the amount and respects credit authorization $allowPayLater',
      (tester) async {
        final current = DriverOrder(
          'order',
          3,
          'CLIENTE',
          '41900000002',
          'RUA',
          'Na entrega · Pix',
          120,
          const [],
          null,
          dispatchId: 'trip',
          dispatchStatus: 'in_delivery',
          allowPayLater: allowPayLater,
          lines: const [
            DeliveryLine('line', 'gas', 'GAS', 'exchange', 1, 1, 12000),
          ],
        );
        final gateway = DeliveryGateway();
        replaceOrders(gateway, [current]);
        final session = await prepare(gateway, LocalMemory());
        gateway.online = false;
        await tester.pumpWidget(
          MaterialApp(
            home: Scaffold(
              body: DeliveryDialog(session: session, order: current),
            ),
          ),
        );
        final paid = find.byKey(const Key('delivery-paid'));
        expect(tester.widget<TextFormField>(paid).controller!.text, '120,00');
        final method = find.byType(DropdownButtonFormField<String>);
        await tester.ensureVisible(method);
        await tester.tap(method);
        await tester.pumpAndSettle();
        await tester.tap(find.text('Não recebido').last);
        await tester.pumpAndSettle();
        expect(tester.widget<TextFormField>(paid).controller!.text, '0,00');
        await tester.ensureVisible(find.text('Registrar Entrega'));
        await tester.tap(find.text('Registrar Entrega'));
        await tester.pumpAndSettle();
        if (allowPayLater) {
          expect(session.commands.single.body['paidAmount'], 0);
          expect(session.commands.single.body['paymentMethod'], 'unspecified');
        } else {
          expect(session.commands, isEmpty);
          expect(
            find.text('O cliente não tem autorização para pagar depois.'),
            findsOneWidget,
          );
        }
        expect(tester.takeException(), isNull);
        await tester.pumpWidget(const SizedBox.shrink());
        session.dispose();
      },
    );
  }
  for (final authorized in [true, false]) {
    testWidgets(
      'Collection can differ from the plan only with container authorization $authorized',
      (tester) async {
        final current = DriverOrder(
          'order',
          3,
          'CLIENTE',
          '41900000002',
          'RUA',
          'Na entrega · A combinar',
          120,
          const [],
          null,
          dispatchId: 'trip',
          dispatchStatus: 'in_delivery',
          allowPayLater: true,
          allowContainerReturnLater: authorized,
          lines: const [
            DeliveryLine('line', 'gas', 'GAS', 'exchange', 1, 0, 12000),
          ],
        );
        final gateway = DeliveryGateway();
        replaceOrders(gateway, [current]);
        final session = await prepare(gateway, LocalMemory());
        gateway.online = false;
        await tester.pumpWidget(
          MaterialApp(
            home: Scaffold(
              body: DeliveryDialog(session: session, order: current),
            ),
          ),
        );
        final decrease = find.descendant(
          of: find.byKey(const Key('collected-line')),
          matching: find.byTooltip('Diminuir Vazios Recolhidos'),
        );
        await tester.ensureVisible(decrease);
        if (authorized) {
          await tester.tap(decrease);
          await tester.pumpAndSettle();
        } else {
          expect(
            tester
                .widget<IconButton>(
                  find
                      .descendant(
                        of: find.byKey(const Key('collected-line')),
                        matching: find.byType(IconButton),
                      )
                      .first,
                )
                .onPressed,
            isNull,
          );
        }
        final method = find.byType(DropdownButtonFormField<String>);
        await tester.ensureVisible(method);
        await tester.tap(method);
        await tester.pumpAndSettle();
        await tester.tap(find.text('Não recebido').last);
        await tester.pumpAndSettle();
        await tester.ensureVisible(find.text('Registrar Entrega'));
        await tester.tap(find.text('Registrar Entrega'));
        await tester.pumpAndSettle();
        if (authorized) {
          final command = session.commands.single.body;
          expect(command['paidAmount'], 0);
          expect(command['paymentMethod'], 'unspecified');
          expect((command['items'] as List).single['collectedQuantity'], 0);
        } else {
          expect(
            (session.commands.single.body['items'] as List)
                .single['collectedQuantity'],
            1,
          );
        }
        expect(tester.takeException(), isNull);
        await tester.pumpWidget(const SizedBox.shrink());
        session.dispose();
      },
    );
  }
  test('Doorstep permission survives offline partial deliveries, continuation, cache and restart', () async {
    final gateway = DeliveryGateway(), local = LocalMemory();
    const current = DriverOrder(
      'order',
      3,
      'CLIENTE',
      '41900000002',
      'RUA',
      'Na entrega · Pix',
      240,
      [],
      null,
      dispatchId: 'trip',
      allowPayLater: true,
      allowContainerReturnLater: true,
      lines: [DeliveryLine('line', 'gas', 'GAS', 'exchange', 2, 0, 12000)],
    );
    replaceOrders(gateway, [current]);
    var session = await prepare(gateway, local);
    gateway.online = false;
    expect(await session.recordDelivery(current), isTrue);
    await idle(session);
    expect(
      await session.recordDelivery(
        session.visibleOperation!.orders.single,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 1,
            'collectedQuantity': 0,
          },
        ],
      ),
      isTrue,
    );
    await idle(session);
    session.dispose();
    session = DriverSession(gateway, local: local);
    await session.restoreSavedAccess();
    await idle(session);
    final next = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchStatus == 'assigned',
    );
    expect(next.lines.single.deferred, 0);
    expect(next.allowContainerReturnLater, isTrue);
    expect(next.deferredLimit(next.lines.single), 1);
    expect(await session.recordDelivery(next), isTrue);
    await idle(session);
    final started = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchStatus == 'in_delivery',
    );
    expect(
      await session.recordDelivery(
        started,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 1,
            'collectedQuantity': 0,
          },
        ],
      ),
      isTrue,
    );
    await idle(session);
    expect(session.commands, hasLength(4));
    expect(
      session.visibleOperation!.orders.every(
        (o) => o.dispatchStatus == 'delivered',
      ),
      isTrue,
    );
    final legacy = cacheOperation(gateway.operation);
    ((legacy['orders'] as List).single as Json).remove('containerReturns');
    final previous = readOperation(legacy).orders.single;
    expect(previous.allowContainerReturnLater, isNull);
    expect(previous.deferredLimit(previous.lines.single), 0);
    session.dispose();
  });
}
