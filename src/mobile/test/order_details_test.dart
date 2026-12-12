import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/order_details_page.dart';

import 'delivery_test.dart' as fixtures;

const detailedOrder = DriverOrder(
  'order',
  1,
  'CLIENTE COM NOME COMPLETO PARA ENTREGA',
  '41900000002',
  'RUA DAS ARAUCÁRIAS, 1234 · BAIRRO CENTRO\nCURITIBA/PR · CEP 80000-000\nCASA DOS FUNDOS · ENTRADA PELA LATERAL',
  'Pagamento posterior · Pix',
  240,
  ['2 × GAS · Carga'],
  'ENTREGAR NA PORTARIA. O CLIENTE AGUARDA NO LOCAL INDICADO NO ENDEREÇO.',
  dispatchId: 'trip',
  dispatchNumber: 2,
  allowPayLater: true,
  lines: [
    DeliveryLine(
      'line',
      'gas',
      'BOTIJÃO DE GÁS 13 KG',
      'exchange',
      2,
      1,
      12000,
    ),
  ],
  deliveryProgress: OrderDeliveryProgress(3, 1, [
    DeliveryPendingItem('line', 'gas', 'BOTIJÃO DE GÁS 13 KG', 'exchange', 2),
  ]),
);

void main() {
  for (final layout in [
    (
      name: 'phone',
      size: const Size(375, 812),
      scale: 1.0,
      dark: false,
      reducedMotion: false,
    ),
    (
      name: 'landscape',
      size: const Size(844, 390),
      scale: 1.0,
      dark: false,
      reducedMotion: false,
    ),
    (
      name: 'large text',
      size: const Size(320, 800),
      scale: 2.0,
      dark: false,
      reducedMotion: false,
    ),
    (
      name: 'tablet dark',
      size: const Size(1024, 768),
      scale: 1.3,
      dark: true,
      reducedMotion: true,
    ),
  ]) {
    testWidgets(
      'Fullscreen order keeps safe header, total and actions visible in ${layout.name}',
      (tester) async {
        tester.view.physicalSize = layout.size;
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final gateway = fixtures.DeliveryGateway();
        fixtures.replaceOrders(gateway, [detailedOrder]);
        final session = await fixtures.prepare(gateway, fixtures.LocalMemory());
        await tester.pumpWidget(
          MaterialApp(
            theme: ThemeData(
              colorScheme: ColorScheme.fromSeed(
                seedColor: const Color(0xFF145343),
                brightness: layout.dark ? Brightness.dark : Brightness.light,
              ),
            ),
            builder: (context, child) => MediaQuery(
              data: MediaQuery.of(context).copyWith(
                padding: const EdgeInsets.only(top: 24, bottom: 24),
                textScaler: TextScaler.linear(layout.scale),
                disableAnimations: layout.reducedMotion,
              ),
              child: child!,
            ),
            home: Builder(
              builder: (context) => Scaffold(
                body: Center(
                  child: TextButton(
                    onPressed: () => showDialog<void>(
                      context: context,
                      useSafeArea: false,
                      barrierDismissible: false,
                      builder: (_) => OrderDetailsPage(
                        session: session,
                        orderId: 'order',
                        dispatchId: 'trip',
                      ),
                    ),
                    child: const Text('Abrir Detalhes'),
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.tap(find.text('Abrir Detalhes'));
        await tester.pumpAndSettle();
        final page = find.byType(OrderDetailsPage);
        final header = find.byKey(const Key('order-details-header'));
        final footer = find.byKey(const Key('order-details-footer'));
        final headerRect = tester.getRect(header),
            footerRect = tester.getRect(footer);
        expect(
          tester.getRect(
            find.descendant(of: page, matching: find.byType(Scaffold)),
          ),
          Offset.zero & layout.size,
        );
        expect(headerRect.top, 24);
        expect(footerRect.bottom, layout.size.height - 24);
        expect(
          find.descendant(of: header, matching: find.text('Pedido #000001')),
          findsOneWidget,
        );
        expect(
          find.descendant(of: footer, matching: find.text('R\$ 240,00')),
          findsOneWidget,
        );
        expect(
          tester.getRect(find.text('Iniciar Continuação')).bottom,
          lessThanOrEqualTo(footerRect.bottom),
        );
        expect(find.text(detailedOrder.customer), findsOneWidget);
        expect(find.text(detailedOrder.address), findsOneWidget);
        expect(find.text('(41) 90000-0002'), findsOneWidget);
        expect(
          find.text('2 × BOTIJÃO DE GÁS 13 KG - Carga', findRichText: true),
          findsNWidgets(2),
        );
        final semantics = tester.ensureSemantics();
        expect(
          tester
              .getSemantics(find.byKey(const Key('order-details-total')))
              .label,
          'Total do Pedido: R\$ 240,00',
        );
        if (layout.name == 'phone') {
          await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
        }
        semantics.dispose();
        await tester.ensureVisible(find.text(detailedOrder.notes!));
        await tester.pumpAndSettle();
        expect(tester.getRect(header), headerRect);
        expect(tester.getRect(footer), footerRect);
        expect(tester.takeException(), isNull);
        await tester.binding.handlePopRoute();
        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();
        expect(page, findsOneWidget);
        session.busy = true;
        session.notifyListeners();
        await tester.pump();
        expect(
          tester
              .widget<IconButton>(
                find.byWidgetPredicate(
                  (w) => w is IconButton && w.tooltip == 'Fechar janela',
                ),
              )
              .onPressed,
          isNull,
        );
        expect(
          tester
              .widget<TextButton>(find.widgetWithText(TextButton, 'Cancelar'))
              .onPressed,
          isNull,
        );
        session.busy = false;
        session.notifyListeners();
        await tester.pump();
        await tester.tap(find.byTooltip('Fechar janela'));
        await tester.pumpAndSettle();
        expect(page, findsNothing);
        expect(session.commands, isEmpty);
        await tester.pumpWidget(const SizedBox.shrink());
        session.dispose();
      },
    );
  }
}
