import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/delivery_map_canvas.dart';
import 'package:onentrega_driver/delivery_route_page.dart';
import 'package:onentrega_driver/data/delivery_store.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/data/route_models.dart';
import 'package:onentrega_driver/itinerary_page.dart';
import 'package:onentrega_driver/location_tracker.dart';

import '../test/delivery_route_test.dart' as single;
import '../test/itinerary_test.dart' as itinerary;
import '../test/location_tracker_test.dart' as gps;

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets(
    'native itinerary renders numbered stops and driver reordering changes the route',
    (tester) async {
      final source = gps.FakeLocations(),
          gateway = itinerary.ItineraryGateway();
      final cached = cacheOperation(gateway.operation);
      (cached['shift'] as Json)['unitLocation'] = {
        'latitude': -25.395,
        'longitude': -49.295,
      };
      gateway.operation = readOperation(cached);
      final session = await single.prepare(gateway, source, DateTime.now);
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
            home: ItineraryPage(
              session: session,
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
        expect(
          tester
              .widget<DeliveryMapCanvas>(find.byType(DeliveryMapCanvas))
              .stopNumbers,
          [1, 2, 3],
        );
        expect(gateway.calculations, 1);
        await tester.ensureVisible(find.byTooltip('Descer parada 1'));
        await tester.tap(find.byTooltip('Descer parada 1'));
        await tester.pump();
        await tester.ensureVisible(find.text('Salvar Ordem'));
        await tester.tap(find.text('Salvar Ordem'));
        await tester.pump(const Duration(seconds: 1));
        expect(gateway.saved, ['trip2', 'trip', 'trip3']);
        final map = tester.widget<DeliveryMapCanvas>(
          find.byType(DeliveryMapCanvas),
        );
        expect(map.route!.stops.first.customer, 'CLIENTE B');
        expect(map.stops.first.latitude, -25.42);
        expect(source.subscriptions, 1);
        await tester.tap(find.byTooltip('Ver Rota Completa'));
        // Keep the first stop visible for native screenshot inspection.
        await tester.ensureVisible(find.text('Próxima Parada · #000002'));
        await tester.pump(const Duration(seconds: 1));
        final viewport = tester.getRect(find.byType(DeliveryMapCanvas));
        for (var i = 0; i < 3; i++) {
          final marker = find.byKey(Key('delivery-map-stop-$i'));
          expect(marker, findsOneWidget);
          expect(viewport.overlaps(tester.getRect(marker)), isTrue);
        }
        final driverMarker = find.byKey(const Key('delivery-map-driver'));
        expect(driverMarker, findsOneWidget);
        expect(viewport.overlaps(tester.getRect(driverMarker)), isTrue);
        final branchMarker = find.byKey(const Key('delivery-map-branch'));
        expect(branchMarker, findsOneWidget);
        expect(viewport.overlaps(tester.getRect(branchMarker)), isTrue);
        expect(find.byIcon(Icons.storefront_outlined), findsOneWidget);
        final before = tester.getRect(driverMarker);
        source.controller.add(
          DriverFix(-25.401, -49.3, 5, DateTime.now(), mocked: true),
        );
        await tester.pump();
        expect(
          tester
              .widget<DeliveryMapCanvas>(find.byType(DeliveryMapCanvas))
              .fix!
              .latitude,
          -25.401,
        );
        for (
          var attempt = 0;
          attempt < 20 && tester.getRect(driverMarker) == before;
          attempt++
        ) {
          await tester.pump(const Duration(milliseconds: 200));
        }
        expect(tester.getRect(driverMarker), isNot(before));
        await tester.drag(find.byType(DeliveryMapCanvas), const Offset(50, 30));
        await tester.pump(const Duration(seconds: 1));
        await tester.tap(find.byTooltip('Ver Rota Completa'));
        await tester.pump(const Duration(seconds: 1));
        if (const bool.fromEnvironment('HOLD_ITINERARY_QA')) {
          debugPrint('ITINERARY_QA_READY');
          await Future<void>.delayed(const Duration(seconds: 25));
        }
        expect(find.text('Google Maps'), findsNothing);
        await tester.ensureVisible(
          find.byTooltip('Ver Rota do Pedido #000002 · Viagem 1'),
        );
        await tester.tap(
          find.byTooltip('Ver Rota do Pedido #000002 · Viagem 1'),
        );
        await tester.pump(const Duration(seconds: 1));
        expect(find.text('Rota da Entrega'), findsOneWidget);
        expect(
          tester
              .widget<DeliveryMapCanvas>(
                find.descendant(
                  of: find.byType(DeliveryRoutePage),
                  matching: find.byType(DeliveryMapCanvas),
                ),
              )
              .branchLocation,
          const RoutePoint(-25.395, -49.295),
        );
        await tester.ensureVisible(find.text('Google Maps'));
        await tester.tap(find.text('Google Maps'));
        await tester.pump();
        expect(navigation!.queryParameters['destination'], '-25.42,-49.32');
        expect(tester.takeException(), isNull);
      } finally {
        await tester.pumpWidget(const SizedBox());
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets('branch stays a store marker when driver GPS is unavailable', (
    tester,
  ) async {
    await tester.pumpWidget(
      const MaterialApp(
        home: Scaffold(
          body: SizedBox(
            height: 350,
            child: DeliveryMapCanvas(
              destination: RoutePoint(-25.41, -49.31),
              fix: null,
              route: null,
              vehicleType: 'motorcycle',
              branchLocation: RoutePoint(-25.395, -49.295),
              branchName: 'BASE TESTE',
            ),
          ),
        ),
      ),
    );
    final marker = find.byKey(const Key('delivery-map-branch'));
    for (
      var attempt = 0;
      attempt < 40 && marker.evaluate().isEmpty;
      attempt++
    ) {
      await tester.pump(const Duration(milliseconds: 500));
    }
    await tester.pump(const Duration(seconds: 1));
    expect(marker, findsOneWidget);
    expect(find.byKey(const Key('delivery-map-driver')), findsNothing);
    expect(find.byKey(const Key('delivery-map-stop-0')), findsOneWidget);
    expect(find.text('Filial · BASE TESTE'), findsOneWidget);
    expect(find.byIcon(Icons.storefront_outlined), findsOneWidget);
    expect(
      tester
          .getRect(find.byType(DeliveryMapCanvas))
          .overlaps(tester.getRect(marker)),
      isTrue,
    );
    expect(tester.takeException(), isNull);
    await tester.pumpWidget(const SizedBox());
  });
}
