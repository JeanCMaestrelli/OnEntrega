import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/delivery_map_canvas.dart';
import 'package:onentrega_driver/delivery_route_page.dart';
import 'package:onentrega_driver/location_tracker.dart';

import '../test/delivery_route_test.dart' as route;
import '../test/location_tracker_test.dart' as gps;

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets(
    'native map renders route and shared GPS with synthetic operation data',
    (tester) async {
      final source = gps.FakeLocations(), gateway = route.RouteGateway();
      final session = await route.prepare(gateway, source, DateTime.now);
      Uri? navigation;
      try {
        await tester.pump();
        source.controller.add(
          DriverFix(-25.4, -49.3, 5, DateTime.now(), mocked: true),
        );
        await tester.pump();
        await tester.pumpWidget(
          MaterialApp(
            theme: ThemeData(
              colorScheme: ColorScheme.fromSeed(
                seedColor: const Color(0xFF145343),
              ),
            ),
            home: DeliveryRoutePage(
              session: session,
              orderId: 'order',
              dispatchId: 'trip',
              launchNavigation: (url) async {
                navigation = url;
                return false;
              },
            ),
          ),
        );
        for (var attempt = 0; attempt < 90; attempt++) {
          await tester.pump(const Duration(milliseconds: 500));
          final button = find.byWidgetPredicate(
            (w) => w is IconButton && w.tooltip == 'Ver Rota Completa',
          );
          if (button.evaluate().isNotEmpty &&
              tester.widget<IconButton>(button).onPressed != null) {
            break;
          }
        }
        expect(
          tester
              .widget<IconButton>(
                find.byWidgetPredicate(
                  (w) => w is IconButton && w.tooltip == 'Ver Rota Completa',
                ),
              )
              .onPressed,
          isNotNull,
        );
        expect(
          find.textContaining('Não foi possível carregar o mapa.'),
          findsNothing,
        );
        expect(find.text('1,8 km · 5 min'), findsOneWidget);
        expect(gateway.routeCalls, 1);
        // A new local fix moves the marker through the existing subscription, without a new provider request.
        source.controller.add(
          DriverFix(-25.4001, -49.3, 5, DateTime.now(), mocked: true),
        );
        await tester.pump(const Duration(milliseconds: 500));
        expect(
          tester
              .widget<DeliveryMapCanvas>(find.byType(DeliveryMapCanvas))
              .fix
              ?.latitude,
          -25.4001,
        );
        expect(source.subscriptions, 1);
        expect(gateway.routeCalls, 1);
        await tester.tap(find.byTooltip('Ver Rota Completa'));
        await tester.pump(const Duration(seconds: 1));
        if (const bool.fromEnvironment('HOLD_MAP_QA')) {
          debugPrint('MAP_QA_READY');
          await Future<void>.delayed(const Duration(seconds: 20));
        }
        // The launcher is injected: this test never transmits the point to Google or Waze.
        await tester.ensureVisible(find.text('Google Maps'));
        await tester.tap(find.text('Google Maps'));
        await tester.pump();
        expect(navigation?.queryParameters['destination'], '-25.41,-49.31');
        expect(tester.takeException(), isNull);
      } finally {
        await tester.pumpWidget(const SizedBox());
        session.dispose();
        await source.controller.close();
      }
    },
  );
}
