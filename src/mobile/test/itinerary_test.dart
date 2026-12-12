import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/data/route_models.dart';
import 'package:onentrega_driver/delivery_route_page.dart';
import 'package:onentrega_driver/itinerary_controller.dart';
import 'package:onentrega_driver/itinerary_page.dart';
import 'package:onentrega_driver/location_tracker.dart';

import 'delivery_route_test.dart' as single;
import 'location_tracker_test.dart' as gps;

const stops = [
  ItineraryStop(
    dispatchId: 'trip',
    orderId: 'order',
    number: 1,
    tripNumber: 1,
    customer: 'CLIENTE A',
    address: 'RUA A, 10',
    status: 'assigned',
    destination: RoutePoint(-25.41, -49.31),
  ),
  ItineraryStop(
    dispatchId: 'trip2',
    orderId: 'order2',
    number: 2,
    tripNumber: 1,
    customer: 'CLIENTE B',
    address: 'RUA B, 20',
    status: 'assigned',
    destination: RoutePoint(-25.42, -49.32),
  ),
  ItineraryStop(
    dispatchId: 'trip3',
    orderId: 'order3',
    number: 3,
    tripNumber: 1,
    customer: 'CLIENTE C',
    address: 'RUA C, 30',
    status: 'assigned',
    destination: RoutePoint(-25.43, -49.33),
  ),
];

class ItineraryGateway extends single.RouteGateway {
  ItineraryGateway() {
    operation = operation.withOrders(
      stops
          .map(
            (s) => DriverOrder(
              s.orderId,
              s.number,
              s.customer,
              '41900000002',
              s.address,
              'Pix',
              120,
              const ['1 × GAS · Carga'],
              null,
              dispatchId: s.dispatchId,
              dispatchNumber: s.tripNumber,
              destination: DeliveryDestination(
                s.destination!.latitude,
                s.destination!.longitude,
              ),
            ),
          )
          .toList(),
    );
  }
  DriverItinerary plan = const DriverItinerary(
    'shift',
    'ENTREGADOR TESTE',
    'v1',
    true,
    stops,
  );
  int loads = 0, saves = 0, calculations = 0;
  List<String>? saved;
  Object? saveFailure, calculationFailure;
  Completer<DeliveryRoute>? pendingCalculation;
  @override
  Future<DeliveryRoute> calculateRoute(
    String companyId,
    String orderId,
    String dispatchId,
  ) async {
    final stop = plan.stops.singleWhere(
      (s) => s.orderId == orderId && s.dispatchId == dispatchId,
    );
    routeCalls++;
    lastRequest = (companyId, orderId, dispatchId);
    return DeliveryRoute(
      orderId: orderId,
      shiftId: plan.shiftId,
      origin: origin,
      destination: stop.destination!,
      calculatedAt: DateTime.now(),
      originCapturedAt: DateTime.now(),
      mode: 'motorcycle',
      lines: [
        [origin, stop.destination!],
      ],
      distanceMeters: 1000,
      durationSeconds: 180,
    );
  }

  @override
  Future<DriverItinerary> loadItinerary(
    String companyId,
    String shiftId,
  ) async {
    loads++;
    return plan;
  }

  @override
  Future<DriverItinerary> reorderItinerary(
    String companyId,
    String shiftId,
    String version,
    List<String> ids,
  ) async {
    saves++;
    saved = ids;
    if (saveFailure != null) {
      throw saveFailure!;
    }
    plan = DriverItinerary(
      'shift',
      plan.driverName,
      'v${saves + 1}',
      true,
      ids
          .map((id) => plan.stops.singleWhere((s) => s.dispatchId == id))
          .toList(),
    );
    return plan;
  }

  DeliveryRoute result() => DeliveryRoute(
    orderId: plan.stops.first.orderId,
    shiftId: plan.shiftId,
    origin: origin,
    destination: plan.stops.last.destination!,
    calculatedAt: DateTime.now(),
    originCapturedAt: DateTime.now(),
    mode: 'motorcycle',
    lines: [
      [origin, ...plan.stops.map((s) => s.destination!)],
    ],
    distanceMeters: 2500,
    durationSeconds: 400,
    stops: plan.stops,
    itineraryVersion: plan.version,
  );
  @override
  Future<DeliveryRoute> calculateItinerary(
    String companyId,
    String shiftId,
  ) async {
    calculations++;
    if (calculationFailure != null) {
      throw calculationFailure!;
    }
    return pendingCalculation == null ? result() : pendingCalculation!.future;
  }
}

void main() {
  testWidgets(
    'GPS does not reload the stop list or recalculate every two seconds and driver reorder changes the shared itinerary',
    (tester) async {
      var now = DateTime.utc(2026, 12, 9);
      final gateway = ItineraryGateway(), source = gps.FakeLocations();
      final session = await single.prepare(gateway, source, () => now);
      await tester.pump();
      source.controller.add(DriverFix(-25.4, -49.3, 5, now));
      await tester.pump();
      final controller = ItineraryController(session, now: () => now);
      try {
        await tester.pump();
        expect(controller.stops.length, 3);
        expect(gateway.loads, 1);
        expect(gateway.calculations, 1);
        now = now.add(const Duration(seconds: 2));
        source.controller.add(DriverFix(-25.4001, -49.3, 5, now));
        await tester.pump();
        expect(gateway.loads, 1);
        expect(gateway.calculations, 1);
        expect(source.subscriptions, 1);
        controller.move(1, -1);
        expect(controller.dirty, isTrue);
        expect(controller.route, isNull);
        await controller.save();
        await tester.pump();
        expect(gateway.saved, ['trip2', 'trip', 'trip3']);
        expect(controller.next!.customer, 'CLIENTE B');
        expect(controller.dirty, isFalse);
        expect(controller.route!.stops.first.dispatchId, 'trip2');
        now = now.add(const Duration(seconds: 31));
        gateway.origin = const RoutePoint(-25.403, -49.3);
        source.controller.add(DriverFix(-25.403, -49.3, 5, now));
        await tester.pump();
        expect(gateway.calculations, 3);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets(
    'remote changes preserve an unsaved draft and conflict requires an explicit refresh',
    (tester) async {
      final now = DateTime.now(),
          gateway = ItineraryGateway(),
          source = gps.FakeLocations();
      final session = await single.prepare(gateway, source, () => now);
      final controller = ItineraryController(session);
      try {
        await tester.pump();
        controller.move(0, 1);
        gateway.saveFailure = const ApiFailure(
          'O itinerário mudou.',
          status: 409,
        );
        await controller.save();
        expect(controller.changedElsewhere, isTrue);
        expect(controller.stops.first.dispatchId, 'trip2');
        gateway.plan = DriverItinerary(
          'shift',
          'ENTREGADOR TESTE',
          'v3',
          true,
          stops.reversed.toList(),
        );
        session.location!.live!.onItineraryChanged?.call();
        await tester.pump();
        expect(controller.stops.first.dispatchId, 'trip2');
        expect(controller.dirty, isTrue);
        await controller.refresh(discard: true);
        expect(controller.stops.first.dispatchId, 'trip3');
        expect(controller.changedElsewhere, isFalse);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets(
    'server invalidation advances to the next stop without recreating GPS tracking',
    (tester) async {
      final now = DateTime.now(),
          gateway = ItineraryGateway(),
          source = gps.FakeLocations();
      final session = await single.prepare(gateway, source, () => now);
      await tester.pump();
      source.controller.add(DriverFix(-25.4, -49.3, 5, now));
      await tester.pump();
      final controller = ItineraryController(session);
      try {
        await tester.pump();
        expect(controller.next!.dispatchId, 'trip');
        gateway.plan = DriverItinerary(
          'shift',
          'ENTREGADOR TESTE',
          'v2',
          true,
          stops.skip(1).toList(),
        );
        session.location!.live!.onItineraryChanged?.call();
        await tester.pump();
        expect(controller.next!.dispatchId, 'trip2');
        expect(controller.route!.itineraryVersion, 'v2');
        expect(source.subscriptions, 1);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets(
    'transient route failure retains the last path and logout fences a delayed response',
    (tester) async {
      final now = DateTime.now(),
          gateway = ItineraryGateway(),
          source = gps.FakeLocations();
      final session = await single.prepare(gateway, source, () => now);
      await tester.pump();
      source.controller.add(DriverFix(-25.4, -49.3, 5, now));
      await tester.pump();
      final controller = ItineraryController(session);
      try {
        await tester.pump();
        final previous = controller.route;
        expect(previous, isNotNull);
        gateway.calculationFailure = const ApiFailure(
          'Sem conexão',
          unavailable: true,
        );
        await controller.calculate();
        expect(controller.route, same(previous));
        gateway.calculationFailure = null;
        gateway.pendingCalculation = Completer();
        final result = gateway.result();
        final pending = controller.calculate();
        await tester.pump();
        await session.signOut();
        gateway.pendingCalculation!.complete(result);
        await pending;
        expect(controller.available, isFalse);
        expect(controller.route, isNull);
        expect(controller.stops, isEmpty);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets(
    'itinerary cards open the selected trip route and arrows only reorder stops',
    (tester) async {
      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });
      final now = DateTime.now(),
          gateway = ItineraryGateway(),
          source = gps.FakeLocations();
      final session = await single.prepare(gateway, source, () => now);
      Uri? launched;
      await tester.pumpWidget(
        MaterialApp(
          home: ItineraryPage(
            session: session,
            mapBuilder: (_, _) => const ColoredBox(
              key: Key('itinerary-map'),
              color: Colors.green,
            ),
            deliveryMapBuilder: (_, _) => const ColoredBox(
              key: Key('selected-route-map'),
              color: Colors.green,
            ),
            launchNavigation: (url) async {
              launched = url;
              return false;
            },
          ),
        ),
      );
      await tester.pump();
      expect(find.text('Meu Itinerário'), findsOneWidget);
      expect(find.byKey(const Key('itinerary-map')), findsOneWidget);
      expect(find.text('Google Maps'), findsNothing);
      expect(find.text('Waze'), findsNothing);
      final move = find.byWidgetPredicate(
        (w) => w is IconButton && w.tooltip == 'Descer parada 1',
      );
      await tester.ensureVisible(move);
      await tester.tap(move);
      await tester.pump();
      await tester.ensureVisible(find.text('Salvar Ordem'));
      await tester.tap(find.text('Salvar Ordem'));
      await tester.pump();
      expect(gateway.saved, ['trip2', 'trip', 'trip3']);
      expect(find.byType(DeliveryRoutePage), findsNothing);
      // Open the third card, not the next stop or the first loaded order.
      final card = find.byKey(const ValueKey('itinerary-stop-trip3'));
      final title = find.descendant(
        of: card,
        matching: find.text('#000003 · CLIENTE C'),
      );
      await tester.ensureVisible(title);
      await tester.tap(title);
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));
      expect(find.text('Rota da Entrega'), findsOneWidget);
      expect(
        find.descendant(
          of: find.byType(DeliveryRoutePage),
          matching: find.text('#000003 · CLIENTE C'),
        ),
        findsOneWidget,
      );
      expect(find.byKey(const Key('selected-route-map')), findsOneWidget);
      await tester.ensureVisible(find.text('Google Maps'));
      await tester.tap(find.text('Google Maps'));
      await tester.pump();
      expect(launched!.queryParameters['destination'], '-25.43,-49.33');
      expect(launched!.queryParameters.containsKey('waypoints'), isFalse);
      await tester.tap(find.byTooltip('Fechar Mapa'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));
      expect(find.text('Meu Itinerário'), findsOneWidget);
      expect(find.text('Google Maps'), findsNothing);
      final icon = find.byTooltip('Ver Rota do Pedido #000002 · Viagem 1');
      await tester.ensureVisible(icon);
      await tester.tap(icon);
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));
      final selectedRoute = tester.widget<DeliveryRoutePage>(
        find.byType(DeliveryRoutePage),
      );
      expect(selectedRoute.orderId, 'order2');
      expect(selectedRoute.dispatchId, 'trip2');
      expect(source.subscriptions, 1);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox());
      session.dispose();
      await source.controller.close();
    },
  );
}
