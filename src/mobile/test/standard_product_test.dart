import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/data/delivery_store.dart';
import 'package:onentrega_driver/delivery_dialog.dart';
import 'package:onentrega_driver/quantity_selector.dart';
import 'package:onentrega_driver/session.dart';

import 'delivery_test.dart' as fixtures;

const mixed = DriverOrder(
  'mixed',
  6,
  'CLIENTE',
  '41900000001',
  'RUA TESTE',
  'Pix',
  157.5,
  [],
  null,
  dispatchId: 'trip',
  lines: [
    DeliveryLine(
      'unit-line',
      'unit-product',
      'PRODUTO COMUM',
      'unit',
      3,
      0,
      1250,
    ),
    DeliveryLine('gas-line', 'gas', 'GÁS', 'exchange', 1, 0, 12000),
  ],
);
fixtures.DeliveryGateway mixedGateway({DriverOrder order = mixed}) {
  final gateway = fixtures.DeliveryGateway(),
      old = fixtures.DeliveryGateway().operation;
  gateway.operation = OperationAccess(
    old.active,
    old.shift,
    old.vehicles,
    cargo: const [
      CargoBalance(
        'unit-product',
        'PRODUTO COMUM',
        10,
        0,
        productKind: 'standard',
      ),
      CargoBalance('gas', 'GÁS', 5, 0),
    ],
    orders: [order],
    ordersTotal: 1,
  );
  return gateway;
}

void main() {
  test('unit cargo labels and kind survive cache while legacy cargo remains container based', () {
    final gateway = mixedGateway();
    final cached = readOperation(cacheOperation(gateway.operation));
    expect(cached.cargo.first.productKind, 'standard');
    expect(cached.orders.single.lines.first.modeLabel, 'Venda por Unidade');
    expect(cargoSummary(cached.cargo), '5 cheios · 0 vazios · 10 unidades');
    expect(stockQuantities(10, 0, 'standard'), '10 unidades');
    final legacy = cacheOperation(gateway.operation);
    ((legacy['cargo'] as List).last as Json).remove('productKind');
    expect(readOperation(legacy).cargo.last.productKind, 'container');
    expect(
      const OrderCargoPending(
        'PRODUTO',
        2,
        0,
        productKind: 'standard',
      ).quantity,
      '2 unidades',
    );
  });
  test('mixed partial delivery works offline, restores a unit continuation and replays without losing kind or creating empties', () async {
    final gateway = mixedGateway(), local = fixtures.LocalMemory();
    var session = await fixtures.prepare(gateway, local);
    gateway.online = false;
    expect(await session.recordDelivery(mixed), isTrue);
    await fixtures.idle(session);
    final started = session.visibleOperation!.orders.single;
    expect(
      await session.recordDelivery(
        started,
        items: [
          {
            'orderItemId': 'unit-line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
          {
            'orderItemId': 'gas-line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
        ],
        paidCents: 13250,
        paymentMethod: 'pix',
      ),
      isFalse,
    );
    expect(
      await session.recordDelivery(
        started,
        items: [
          {
            'orderItemId': 'unit-line',
            'deliveredQuantity': 1,
            'collectedQuantity': 0,
          },
          {
            'orderItemId': 'gas-line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
        ],
        paidCents: 13250,
        paymentMethod: 'pix',
      ),
      isTrue,
    );
    await fixtures.idle(session);
    session.dispose();
    session = DriverSession(gateway, local: local);
    await session.restoreSavedAccess();
    await fixtures.idle(session);
    final cargo = session.visibleOperation!.cargo.first;
    expect(cargo.full, 9);
    expect(cargo.empty, 0);
    expect(cargo.productKind, 'standard');
    final next = session.visibleOperation!.orders.singleWhere(
      (o) => o.dispatchStatus == 'assigned',
    );
    expect(next.lines.single.mode, 'unit');
    expect(next.lines.single.quantity, 2);
    expect(next.lines.single.deferred, 0);
    expect(next.items.single, contains('Venda por Unidade'));
    expect(next.pendingCargo, isEmpty);
    expect(session.visibleOperation!.cargo.last.empty, 1);
    gateway.online = true;
    gateway.loseResponse = true;
    await session.syncDeliveries(retry: true);
    await session.syncDeliveries(retry: true);
    expect(session.commands, isEmpty);
    expect(gateway.applied, hasLength(2));
    expect(session.visibleOperation!.cargo.first.productKind, 'standard');
    expect(session.visibleOperation!.cargo.first.full, 9);
    expect(session.visibleOperation!.cargo.first.empty, 0);
    session.dispose();
  });
  testWidgets(
    'unit confirmation limits quantity and omits the collection controls on a phone',
    (tester) async {
      tester.view.physicalSize = const Size(360, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      const current = DriverOrder(
        'order',
        7,
        'CLIENTE',
        '41900000001',
        'RUA',
        'Pix',
        37.5,
        [],
        null,
        dispatchId: 'trip',
        dispatchStatus: 'in_delivery',
        lines: [
          DeliveryLine(
            'unit-line',
            'unit-product',
            'ACENDEDOR',
            'unit',
            3,
            0,
            1250,
          ),
        ],
      );
      final gateway = mixedGateway(order: current),
          store = fixtures.LocalMemory();
      final session = await fixtures.prepare(gateway, store);
      gateway.online = false;
      await tester.pumpWidget(
        MaterialApp(
          home: DeliveryDialog(session: session, order: current),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Vazios Recolhidos'), findsNothing);
      expect(find.textContaining('até 3 unidades'), findsOneWidget);
      final quantity = tester.widget<QuantitySelector>(
        find.byKey(const ValueKey('delivered-unit-line')),
      );
      expect(quantity.max, 3);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
}
