import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/delivery_dialog.dart';
import 'package:onentrega_driver/quantity_selector.dart';
import 'package:onentrega_driver/session.dart';

import 'delivery_test.dart' as fixtures;

const current = DriverOrder(
  'order',
  5,
  'CLIENTE',
  '41900000001',
  'RUA TESTE',
  'Pagamento posterior · Pix',
  120,
  [],
  null,
  customerId: 'customer',
  dispatchId: 'trip',
  dispatchNumber: 2,
  dispatchStatus: 'in_delivery',
  allowPayLater: true,
  allowContainerReturnLater: true,
  containerReturnBalances: {'gas': 2},
  lines: [DeliveryLine('line', 'gas', 'BOTIJAO 13KG', 'exchange', 1, 0, 12000)],
);

void main() {
  test('Offline collection updates the same customer on other trips and preserves other customers', () async {
    DriverOrder other(String id, String customer) => DriverOrder(
      id,
      6,
      'CLIENTE',
      '41900000001',
      'RUA',
      'Pagamento posterior · Pix',
      120,
      [],
      null,
      customerId: customer,
      dispatchId: id,
      dispatchStatus: 'in_delivery',
      allowPayLater: true,
      allowContainerReturnLater: true,
      containerReturnBalances: const {'gas': 2},
      lines: const [
        DeliveryLine('other-line', 'gas', 'GAS', 'exchange', 1, 0, 12000),
      ],
    );
    final gateway = fixtures.DeliveryGateway(cargoFull: 5);
    fixtures.replaceOrders(gateway, [
      current,
      other('same', 'customer'),
      other('different', 'another-customer'),
    ]);
    final session = await fixtures.prepare(gateway, fixtures.LocalMemory());
    gateway.online = false;
    expect(
      await session.recordDelivery(
        current,
        items: [
          {
            'orderItemId': 'line',
            'deliveredQuantity': 1,
            'collectedQuantity': 1,
          },
        ],
        containerReturns: [
          {'productId': 'gas', 'quantity': 2},
        ],
      ),
      isTrue,
    );
    final orders = session.visibleOperation!.orders;
    expect(
      orders.firstWhere((o) => o.id == 'same').containerReturnBalances['gas'],
      0,
    );
    expect(
      orders
          .firstWhere((o) => o.id == 'different')
          .containerReturnBalances['gas'],
      2,
    );
    session.dispose();
  });
  testWidgets(
    'Full-screen confirmation selects bounded quantities, wraps help and records previous returns offline',
    (tester) async {
      tester.view.physicalSize = const Size(320, 740);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final gateway = fixtures.DeliveryGateway(cargoFull: 5),
          store = fixtures.LocalMemory();
      fixtures.replaceOrders(gateway, [current]);
      final session = await fixtures.prepare(gateway, store);
      gateway.online = false;
      await tester.pumpWidget(
        MaterialApp(
          builder: (context, child) => MediaQuery(
            data: MediaQuery.of(context)
                .copyWith(textScaler: TextScaler.linear(1.3)),
            child: child!,
          ),
          home: Builder(
            builder: (context) => Scaffold(
              body: TextButton(
                onPressed: () => showDialog<bool>(
                  context: context,
                  barrierDismissible: false,
                  builder: (_) =>
                      DeliveryDialog(session: session, order: current),
                ),
                child: const Text('Abrir'),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.text('Abrir'));
      await tester.pumpAndSettle();
      final delivered = find.byKey(const Key('delivered-line')),
          collected = find.byKey(const Key('collected-line'));
      await tester.ensureVisible(delivered);
      expect(tester.widget<QuantitySelector>(delivered).max, 1);
      expect(
        find.descendant(of: delivered, matching: find.byType(EditableText)),
        findsNothing,
      );
      final plusDelivered = find
          .descendant(of: delivered, matching: find.byType(IconButton))
          .last;
      expect(tester.widget<IconButton>(plusDelivered).onPressed, isNull);
      expect(tester.widget<QuantitySelector>(collected).max, 3);
      final footer = tester.getRect(find.byKey(const Key('delivery-footer')));
      expect(footer.bottom, lessThanOrEqualTo(740));
      expect(tester.getRect(find.byKey(const Key('delivery-header'))).top, 0);
      await tester.binding.handlePopRoute();
      await tester.pumpAndSettle();
      expect(find.byType(DeliveryDialog), findsOneWidget);
      final quantityButton = find.descendant(
        of: delivered,
        matching: find.byType(TextButton),
      );
      await Scrollable.ensureVisible(
        tester.element(quantityButton),
        alignment: .5,
      );
      await tester.pumpAndSettle();
      await tester.tap(quantityButton);
      await tester.pumpAndSettle();
      expect(find.byType(AlertDialog), findsNothing);
      final selection = find.byKey(
        const ValueKey('quantity-options-Quantidade Entregue'),
      );
      expect(selection, findsOneWidget);
      await tester.binding.handlePopRoute();
      await tester.pumpAndSettle();
      expect(selection, findsNothing);
      expect(find.byType(DeliveryDialog), findsOneWidget);
      await tester.tap(quantityButton);
      await tester.pumpAndSettle();
      await tester.tap(
        find.descendant(of: selection, matching: find.text('0')),
      );
      await tester.pumpAndSettle();
      expect(tester.widget<QuantitySelector>(delivered).value, 0);
      final increaseDelivered = find.descendant(
        of: delivered,
        matching: find.byTooltip('Aumentar Quantidade Entregue'),
      );
      await Scrollable.ensureVisible(
        tester.element(increaseDelivered),
        alignment: .5,
      );
      await tester.pumpAndSettle();
      await tester.tap(increaseDelivered);
      await tester.pumpAndSettle();
      final increaseCollected = find.descendant(
        of: collected,
        matching: find.byTooltip('Aumentar Vazios Recolhidos'),
      );
      await Scrollable.ensureVisible(
        tester.element(increaseCollected),
        alignment: .5,
      );
      await tester.pumpAndSettle();
      for (var i = 0; i < 2; i++) {
        await tester.tap(increaseCollected);
        await tester.pumpAndSettle();
      }
      expect(tester.widget<QuantitySelector>(collected).value, 3);
      expect(
        tester
            .widget<IconButton>(
              find
                  .descendant(of: collected, matching: find.byType(IconButton))
                  .last,
            )
            .onPressed,
        isNull,
      );
      expect(
        find.text('Selecionado: 1 desta entrega e 2 de devoluções anteriores.'),
        findsOneWidget,
      );
      await tester.ensureVisible(find.text('Registrar Entrega'));
      await tester.tap(find.text('Registrar Entrega'));
      await tester.pumpAndSettle();
      final body = session.commands.single.body;
      expect((body['items'] as List).single['deliveredQuantity'], 1);
      expect((body['items'] as List).single['collectedQuantity'], 1);
      expect((body['containerReturns'] as List).single['quantity'], 2);
      expect(session.visibleOperation!.cargo.single.empty, 8);
      expect(
        session.visibleOperation!.orders.single.containerReturnBalances['gas'],
        0,
      );
      expect(
        session
            .visibleOperation!
            .orders
            .single
            .containerReturns
            .single
            .quantity,
        2,
      );
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
      final restored = DriverSession(gateway, local: store);
      await restored.restoreSavedAccess();
      await fixtures.idle(restored);
      expect(restored.visibleOperation!.cargo.single.empty, 8);
      expect(
        restored
            .visibleOperation!
            .orders
            .single
            .containerReturns
            .single
            .quantity,
        2,
      );
      expect(
        (restored.commands.single.body['containerReturns'] as List)
            .single['quantity'],
        2,
      );
      restored.dispose();
    },
  );

  test(
    'A stale or excessive previous return cannot enter the offline queue',
    () async {
      final gateway = fixtures.DeliveryGateway();
      fixtures.replaceOrders(gateway, [current]);
      final session = await fixtures.prepare(gateway, fixtures.LocalMemory());
      gateway.online = false;
      expect(
        await session.recordDelivery(
          current,
          items: [
            {
              'orderItemId': 'line',
              'deliveredQuantity': 1,
              'collectedQuantity': 1,
            },
          ],
          containerReturns: [
            {'productId': 'gas', 'quantity': 3},
          ],
        ),
        isFalse,
      );
      expect(session.commands, isEmpty);
      expect(session.visibleOperation!.cargo.single.empty, 5);
      session.dispose();
    },
  );
}
