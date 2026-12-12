import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/data/delivery_store.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/data/route_models.dart';
import 'package:onentrega_driver/delivery_route_controller.dart';
import 'package:onentrega_driver/delivery_route_page.dart';
import 'package:onentrega_driver/location_tracker.dart';
import 'package:onentrega_driver/session.dart';
import 'package:onentrega_driver/driver_notices.dart';

import 'access_test.dart' as access;
import 'delivery_test.dart' as delivery;
import 'location_tracker_test.dart' as gps;

const destination = DeliveryDestination(-25.41, -49.31, version: 2);
const navigable = DriverOrder(
  'order',
  1,
  'CLIENTE TESTE',
  '41900000002',
  'RUA TESTE, 10',
  'Pix',
  120,
  ['1 × GAS · Carga'],
  null,
  dispatchId: 'trip',
  dispatchNumber: 1,
  destination: destination,
);
DeliveryRoute routeAt(RoutePoint origin) => DeliveryRoute(
  orderId: 'order',
  shiftId: 'shift',
  origin: origin,
  destination: destination,
  calculatedAt: DateTime.utc(2026, 12, 9),
  originCapturedAt: DateTime.utc(2026, 12, 9),
  mode: 'motorcycle',
  lines: [
    [origin, const RoutePoint(-25.405, -49.305), destination],
  ],
  distanceMeters: 1750,
  durationSeconds: 245,
);

class RouteGateway extends delivery.DeliveryGateway {
  RouteGateway() {
    operation = operation.withOrders(const [navigable]);
  }
  int routeCalls = 0;
  (String, String, String)? lastRequest;
  Object? routeFailure;
  Completer<DeliveryRoute>? pendingRoute;
  RoutePoint origin = const RoutePoint(-25.4, -49.3);
  @override
  Future<DeliveryRoute> calculateRoute(
    String companyId,
    String orderId,
    String dispatchId,
  ) async {
    lastRequest = (companyId, orderId, dispatchId);
    routeCalls++;
    if (routeFailure != null) throw routeFailure!;
    return pendingRoute == null ? routeAt(origin) : pendingRoute!.future;
  }
}

const otherTrip = DriverOrder(
  'other-order',
  2,
  'OUTRO CLIENTE',
  '41900000002',
  'OUTRA RUA, 20',
  'Pix',
  120,
  [],
  null,
  dispatchId: 'other-trip',
  dispatchNumber: 2,
  destination: destination,
);

class PagedRouteGateway extends RouteGateway {
  final pages = <int>[];
  OperationAccess page(int number) => OperationAccess(
    operation.active,
    operation.shift,
    operation.vehicles,
    cargo: operation.cargo,
    orders: number == 1 ? [navigable] : [otherTrip],
    ordersTotal: 21,
    ordersPage: number,
    activeOrdersOnly: true,
  );
  @override
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  }) async {
    pages.add(ordersPage);
    return pendingOperation == null
        ? page(ordersPage)
        : pendingOperation!.future;
  }
}

Future<DriverSession> prepare(
  RouteGateway gateway,
  gps.FakeLocations source,
  DateTime Function() now, {
  DriverNotices? notifications,
  LiveLocationChannel? live,
}) async {
  final session = DriverSession(
    gateway,
    local: delivery.LocalMemory(),
    locations: source,
    liveLocations: live ?? gps.FakeLiveLocation(),
    notifications: notifications,
    now: now,
  );
  await session.signIn('41900000001', 'test-only');
  await session.selectCompany(access.a);
  await session.selectBranch(session.access!.branches.single);
  return session;
}

void main() {
  testWidgets(
    'itinerary resolves a trip outside the loaded order page and stops at the last page',
    (tester) async {
      final source = gps.FakeLocations(), gateway = PagedRouteGateway();
      final session = await prepare(gateway, source, DateTime.now);
      try {
        expect(
          await session.prepareDeliveryRoute('other-order', 'other-trip'),
          isTrue,
        );
        expect(gateway.pages, [1, 1, 2]);
        expect(session.visibleOperation!.ordersPage, 2);
        expect(
          session.visibleOperation!.orders.single.dispatchId,
          'other-trip',
        );
        gateway.pages.clear();
        expect(
          await session.prepareDeliveryRoute('missing-order', 'missing-trip'),
          isFalse,
        );
        expect(gateway.pages, [1, 2]);
        expect(session.error, contains('não está mais disponível'));
      } finally {
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets('a paginated trip response cannot restore data after logout', (
    tester,
  ) async {
    final source = gps.FakeLocations(), gateway = PagedRouteGateway();
    final session = await prepare(gateway, source, DateTime.now);
    try {
      gateway.pendingOperation = Completer();
      final pending = session.prepareDeliveryRoute('other-order', 'other-trip');
      await tester.pump();
      await session.signOut();
      gateway.pendingOperation!.complete(gateway.page(2));
      expect(await pending, isFalse);
      expect(session.operation, isNull);
      expect(session.person, isNull);
    } finally {
      session.dispose();
      await source.controller.close();
    }
  });
  testWidgets(
    'route starts the selected delivery once, queues offline and stays open for navigation',
    (tester) async {
      final source = gps.FakeLocations(), gateway = RouteGateway();
      final session = await prepare(gateway, source, DateTime.now);
      gateway.online = false;
      await tester.pumpWidget(
        MaterialApp(
          home: DeliveryRoutePage(
            session: session,
            orderId: 'order',
            dispatchId: 'trip',
            mapBuilder: (_, _) => const ColoredBox(color: Colors.green),
          ),
        ),
      );
      await tester.pump();
      final start = find.byKey(const Key('route-start-delivery'));
      await tester.ensureVisible(start);
      await tester.tap(start);
      await tester.tap(start);
      await tester.pump();
      expect(session.commands, hasLength(1));
      expect(session.commands.single.orderId, 'order');
      expect(session.commands.single.dispatchId, 'trip');
      expect(session.commands.single.kind, 'start');
      expect(
        session.visibleOperation!.orders.single.dispatchStatus,
        'in_delivery',
      );
      expect(find.text('Rota da Entrega'), findsOneWidget);
      expect(start, findsNothing);
      expect(find.textContaining('Início salvo no aparelho'), findsOneWidget);
      gateway.online = true;
      await session.syncDeliveries(retry: true);
      await tester.pump();
      expect(session.commands, isEmpty);
      expect(gateway.applied, hasLength(1));
      expect(find.text('Google Maps'), findsOneWidget);
      expect(find.text('Waze'), findsOneWidget);
      expect(find.text('Viagem 1 · Em Entrega'), findsOneWidget);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox());
      session.dispose();
      await source.controller.close();
    },
  );
  test('destination survives offline cache, progress projection and older cache versions', () {
    final gateway = RouteGateway(),
        encoded = cacheOperation(RouteGateway().operation);
    expect(readOperation(encoded).orders.single.destination, destination);
    expect(navigable.withDeliveryProgress(null).destination?.version, 2);
    ((encoded['orders'] as List).single as Json).remove('destination');
    expect(readOperation(encoded).orders.single.destination, isNull);
    expect(gateway.operation.orders.single.destination, destination);
  });
  test('branch location survives API parsing and offline cache without requiring older caches to have coordinates', () {
    final encoded = cacheOperation(RouteGateway().operation);
    (encoded['shift'] as Json)['unitLocation'] = {
      'latitude': -25.39,
      'longitude': -49.29,
    };
    final operation = readOperation(encoded);
    expect(operation.shift!.branchLocation, const RoutePoint(-25.39, -49.29));
    expect(
      readOperation(cacheOperation(operation)).shift!.branchLocation,
      const RoutePoint(-25.39, -49.29),
    );
    (encoded['shift'] as Json).remove('unitLocation');
    expect(readOperation(encoded).shift!.branchLocation, isNull);
  });
  test('route parsing keeps latitude and longitude order and rejects invalid geometry', () {
    final json = <String, dynamic>{
      'orderId': 'order',
      'shiftId': 'shift',
      'origin': {'latitude': -25.4, 'longitude': -49.3},
      'destination': destination.toJson(),
      'calculatedAt': '2026-12-09T00:00:00Z',
      'originCapturedAt': '2026-12-09T00:00:00Z',
      'mode': 'motorcycle',
      'coordinates': [
        [
          [-49.3, -25.4],
          [-49.31, -25.41],
        ],
      ],
      'distanceMeters': 1750,
      'durationSeconds': 245,
    };
    final route = DeliveryRoute.fromJson(json);
    expect(route.lines.first.first, const RoutePoint(-25.4, -49.3));
    expect(route.distanceLabel, '1,8 km');
    expect(route.durationLabel, '5 min');
    expect(
      () => DeliveryRoute.fromJson({
        ...json,
        'coordinates': [
          [
            [181, 91],
            [0, 0],
          ],
        ],
      }),
      throwsFormatException,
    );
  });
  test('external navigation shares only the saved destination using official HTTPS links', () {
    final google = deliveryNavigationUrl('google', destination),
        waze = deliveryNavigationUrl('waze', destination);
    expect(google.host, 'www.google.com');
    expect(google.queryParameters['destination'], '-25.41,-49.31');
    expect(google.queryParameters['dir_action'], 'navigate');
    expect(waze.host, 'www.waze.com');
    expect(waze.queryParameters['ll'], '-25.41,-49.31');
    expect(waze.queryParameters['navigate'], 'yes');
    expect(google.queryParameters.containsKey('origin'), isFalse);
    expect(google.toString(), isNot(contains('CLIENTE')));
    expect(
      () => deliveryNavigationUrl('waze', const RoutePoint(91, 0)),
      throwsArgumentError,
    );
  });
  testWidgets(
    'route reuses the GPS subscription, limits recalculation and keeps the last itinerary on transient failure',
    (tester) async {
      var now = DateTime.utc(2026, 12, 9);
      final source = gps.FakeLocations(), gateway = RouteGateway();
      final session = await prepare(gateway, source, () => now);
      await tester.pump();
      source.controller.add(DriverFix(-25.4, -49.3, 5, now));
      await tester.pump();
      final controller = DeliveryRouteController(
        session,
        'order',
        'trip',
        now: () => now,
      );
      try {
        await tester.pump();
        expect(
          gateway.routeCalls,
          1,
          reason: controller.blocker ?? controller.error,
        );
        expect(gateway.lastRequest, ('a', 'order', 'trip'));
        expect(controller.route, isNotNull);
        expect(source.subscriptions, 1);
        now = now.add(const Duration(seconds: 2));
        source.controller.add(DriverFix(-25.4001, -49.3, 5, now));
        await tester.pump();
        expect(controller.fix!.latitude, -25.4001);
        expect(gateway.routeCalls, 1);
        now = now.add(const Duration(seconds: 29));
        gateway.origin = const RoutePoint(-25.402, -49.3);
        source.controller.add(DriverFix(-25.402, -49.3, 5, now));
        await tester.pump();
        expect(gateway.routeCalls, 2);
        final previous = controller.route;
        gateway.routeFailure = const ApiFailure(
          'Sem conexão',
          unavailable: true,
        );
        await controller.calculate();
        expect(controller.route, same(previous));
        expect(controller.error, contains('Sem conexão'));
        now = now.add(const Duration(minutes: 1));
        await tester.pump(const Duration(seconds: 5));
        expect(gateway.routeCalls, 3);
        gateway.routeFailure = const ApiFailure('Acesso revogado', status: 404);
        await controller.calculate();
        expect(controller.route, isNull);
        expect(controller.destination, isNull);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets(
    'refreshing the same operation during calculation keeps navigation available for retry',
    (tester) async {
      final now = DateTime.utc(2026, 12, 9),
          source = gps.FakeLocations(),
          gateway = RouteGateway()..pendingRoute = Completer();
      final session = await prepare(gateway, source, () => now);
      await tester.pump();
      source.controller.add(DriverFix(-25.4, -49.3, 5, now));
      await tester.pump();
      final controller = DeliveryRouteController(
        session,
        'order',
        'trip',
        now: () => now,
      );
      try {
        await tester.pump();
        expect(controller.loading, isTrue);
        await session.refreshOperation();
        gateway.pendingRoute!.complete(routeAt(gateway.origin));
        await tester.pump();
        expect(controller.available, isTrue);
        expect(controller.destination, destination);
        expect(controller.blocker, isNull);
        gateway.pendingRoute = null;
        await controller.calculate();
        expect(controller.route, isNotNull);
        expect(controller.error, isNull);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  testWidgets(
    'late route response cannot restore protected data after sign out',
    (tester) async {
      final now = DateTime.utc(2026, 12, 9),
          source = gps.FakeLocations(),
          gateway = RouteGateway()..pendingRoute = Completer();
      final session = await prepare(gateway, source, () => now);
      await tester.pump();
      source.controller.add(DriverFix(-25.4, -49.3, 5, now));
      await tester.pump();
      final controller = DeliveryRouteController(
        session,
        'order',
        'trip',
        now: () => now,
      );
      try {
        await tester.pump();
        expect(
          controller.loading,
          isTrue,
          reason: controller.blocker ?? controller.error,
        );
        await session.signOut();
        gateway.pendingRoute!.complete(routeAt(gateway.origin));
        await tester.pump();
        expect(controller.route, isNull);
        expect(controller.destination, isNull);
        expect(controller.available, isFalse);
      } finally {
        controller.dispose();
        session.dispose();
        await source.controller.close();
      }
    },
  );
  for (final size in [const Size(375, 812), const Size(844, 390)]) {
    testWidgets('map screen and voice navigation controls fit $size', (
      tester,
    ) async {
      tester.view.physicalSize = size;
      tester.view.devicePixelRatio = 1;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });
      final source = gps.FakeLocations(),
          gateway = RouteGateway(),
          now = DateTime.now();
      final session = await prepare(gateway, source, () => now);
      Uri? launched;
      await tester.pumpWidget(
        MaterialApp(
          home: DeliveryRoutePage(
            session: session,
            orderId: 'order',
            dispatchId: 'trip',
            mapBuilder: (_, _) =>
                const ColoredBox(key: Key('route-map'), color: Colors.green),
            launchNavigation: (url) async {
              launched = url;
              return false;
            },
          ),
        ),
      );
      await tester.pump();
      expect(find.text('Rota da Entrega'), findsOneWidget);
      expect(find.byKey(const Key('route-map')), findsOneWidget);
      await tester.ensureVisible(find.text('Google Maps'));
      await tester.tap(find.text('Google Maps'));
      await tester.pump();
      expect(launched?.queryParameters['destination'], '-25.41,-49.31');
      expect(
        find.textContaining('Não foi possível abrir a navegação.'),
        findsOneWidget,
      );
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox());
      session.dispose();
      await source.controller.close();
    });
  }
}
