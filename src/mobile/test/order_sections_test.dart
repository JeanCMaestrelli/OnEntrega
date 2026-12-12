import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/assigned_orders_panel.dart';
import 'package:onentrega_driver/data/delivery_store.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/session.dart';

import 'access_test.dart' as access;
import 'delivery_test.dart' as fixtures;

DriverOrder trip(int number, String status) => DriverOrder(
  'order-$number',
  number,
  'CLIENTE $number',
  '41900000002',
  'RUA TESTE',
  'Pix',
  120,
  const [],
  null,
  dispatchId: 'trip-$number',
  dispatchNumber: 1,
  dispatchStatus: status,
  lines: const [DeliveryLine('line', 'gas', 'GAS', 'exchange', 1, 0, 12000)],
);

Future<void> showPanel(WidgetTester tester, DriverSession session) async {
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
}

void main() {
  testWidgets(
    'Only expanding completed fetches history and collapsing preserves the loaded page',
    (tester) async {
      final gateway = fixtures.DeliveryGateway();
      fixtures.replaceOrders(gateway, [
        trip(1, 'assigned'),
        trip(2, 'in_delivery'),
        trip(3, 'delivered'),
      ]);
      // Previously cached history still refreshes only upon its first expansion.
      gateway.operation = gateway.operation.withOrders(
        gateway.operation.orders,
        completedTotal: 1,
      );
      final session = await fixtures.prepare(gateway, fixtures.LocalMemory());
      await showPanel(tester, session);
      expect(gateway.completedRequests, 0);
      expect(find.text('CLIENTE 1'), findsOneWidget);
      expect(find.text('CLIENTE 2'), findsOneWidget);
      expect(find.text('CLIENTE 3'), findsNothing);
      await tester.tap(find.text('Atribuídos'));
      await tester.pumpAndSettle();
      expect(find.text('CLIENTE 1'), findsNothing);
      expect(find.text('CLIENTE 2'), findsOneWidget);
      await tester.ensureVisible(find.text('Concluídos'));
      await tester.tap(find.text('Concluídos'));
      await tester.pumpAndSettle();
      expect(gateway.completedRequests, 1);
      expect(find.text('CLIENTE 3'), findsOneWidget);
      expect(session.visibleOperation!.completedTotal, 1);
      await tester.ensureVisible(find.text('Concluídos'));
      await tester.tap(find.text('Concluídos'));
      await tester.pumpAndSettle();
      expect(find.text('CLIENTE 3'), findsNothing);
      await tester.ensureVisible(find.byTooltip('Atualizar pedidos'));
      await tester.tap(find.byTooltip('Atualizar pedidos'));
      await tester.pumpAndSettle();
      expect(gateway.completedRequests, 1);
      await tester.ensureVisible(find.text('Concluídos'));
      await tester.tap(find.text('Concluídos'));
      await tester.pumpAndSettle();
      expect(gateway.completedRequests, 1);
      expect(find.text('CLIENTE 3'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );

  testWidgets(
    'Completed history recovers from failure and has pagination separate from active trips',
    (tester) async {
      final gateway = fixtures.DeliveryGateway()..failCompleted = true;
      fixtures.replaceOrders(gateway, [
        trip(1, 'assigned'),
        for (var n = 2; n <= 22; n++) trip(n, 'delivered'),
      ]);
      final session = await fixtures.prepare(gateway, fixtures.LocalMemory());
      await showPanel(tester, session);
      await tester.ensureVisible(find.text('Concluídos'));
      await tester.tap(find.text('Concluídos'));
      await tester.pumpAndSettle();
      expect(find.text('Sem conexão'), findsOneWidget);
      expect(gateway.completedRequests, 1);
      expect(find.text('CLIENTE 1'), findsOneWidget);
      gateway.failCompleted = false;
      await tester.ensureVisible(find.text('Tentar Novamente'));
      await tester.tap(find.text('Tentar Novamente'));
      await tester.pumpAndSettle();
      expect(session.visibleOperation!.completedTotal, 21);
      expect(gateway.completedRequests, 2);
      expect(find.text('CLIENTE 22'), findsNothing);
      final next = find.descendant(
        of: find.byKey(const ValueKey('order-section-delivered')),
        matching: find.text('Próxima'),
      );
      await tester.ensureVisible(next);
      await tester.tap(next);
      await tester.pumpAndSettle();
      expect(session.visibleOperation!.completedPage, 2);
      expect(session.visibleOperation!.ordersPage, 1);
      expect(find.text('CLIENTE 22'), findsOneWidget);
      expect(find.text('CLIENTE 2'), findsNothing);
      expect(find.text('CLIENTE 1'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );

  test(
    'A late history response cannot populate a different company or branch',
    () async {
      final gateway = fixtures.DeliveryGateway()
        ..pendingCompleted = Completer<DriverOrderPage>();
      final session = await fixtures.prepare(gateway, fixtures.LocalMemory());
      final request = session.loadCompletedOrders();
      session.changeCompany();
      gateway.pendingCompleted!.complete(
        DriverOrderPage([trip(3, 'delivered')], 1, 1),
      );
      await request;
      expect(session.operation, isNull);
      expect(session.company, isNull);
      expect(session.completedError, isNull);
      session.dispose();
    },
  );

  test('Active-only cache preserves offline continuation reservations and history metadata', () async {
    final gateway = fixtures.DeliveryGateway();
    final initial = gateway.operation;
    final operation = OperationAccess(
      initial.active,
      initial.shift,
      initial.vehicles,
      cargo: initial.cargo,
      orders: [fixtures.order, trip(9, 'delivered')],
      ordersTotal: 1,
      activeOrdersOnly: true,
      completedTotal: 1,
    );
    final restored = readOperation(cacheOperation(operation));
    expect(restored.activeOrdersOnly, isTrue);
    expect(restored.completedTotal, 1);
    final command = DeliveryCommand(
      'a',
      'a-1',
      'shift',
      fixtures.order.id,
      fixtures.order.dispatchId!,
      'complete',
      {
        'operationId': 'continuation',
        'paidAmount': 120,
        'items': [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
        ],
      },
    );
    final result = projectDelivery(restored, command);
    expect(result.ordersTotal, 1);
    expect(result.completedTotal, 2);
    expect(
      result.orders.where((o) => o.dispatchStatus == 'assigned'),
      hasLength(1),
    );
    expect(
      result.orders
          .singleWhere((o) => o.dispatchId == 'continuation')
          .pendingCargo,
      isEmpty,
    );
    expect(result.cargo.single.reservedFull, 1);
  });

  test(
    'Completed history requests only the selected shift and history page',
    () async {
      final transport = access.FakeTransport([
        const JsonReply(200, {'items': [], 'total': 21, 'page': 2}),
      ]);
      final result = await DriverApi(transport)
          .loadCompletedOrders('a', 'shift', page: 2);
      expect(
        transport.calls.single.path,
        '/api/v1/tenants/a/shifts/shift/orders?page=2&status=delivered',
      );
      expect(result.total, 21);
      expect(result.page, 2);
    },
  );
}
