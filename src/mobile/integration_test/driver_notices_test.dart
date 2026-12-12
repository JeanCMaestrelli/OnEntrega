import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/data/android_notices.dart';
import 'package:onentrega_driver/data/driver_notice.dart';
import 'package:onentrega_driver/driver_notices.dart';
import 'package:onentrega_driver/order_details_page.dart';

import '../test/delivery_route_test.dart' as route;
import '../test/location_tracker_test.dart' as gps;

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  testWidgets(
    'native channel posts in foreground and background; a one-use tap opens current delivery',
    (tester) async {
      final platform = AndroidNoticePlatform(),
          source = gps.FakeLocations(),
          live = gps.FakeLiveLocation();
      final notices = DriverNotices(platform);
      await notices.initialize();
      final session = await route.prepare(
        route.RouteGateway(),
        source,
        DateTime.now,
        notifications: notices,
        live: live,
      );
      DriverNotice event(String id, String kind) {
        final scope = live.scope!;
        return DriverNotice(
          id: id,
          tenantId: scope.companyId,
          unitId: scope.branchId,
          shiftId: scope.shiftId,
          recipientUserId: scope.userId,
          kind: kind,
          createdAt: DateTime.now(),
          orderId: 'order',
          orderNumber: 6,
          dispatchId: 'trip',
        );
      }

      try {
        await tester.pumpWidget(DriverApp(session: session));
        debugPrint('NOTICES_PERMISSION_READY');
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(seconds: 15)),
        );
        await notices.activate();
        expect(notices.status.canNotify, isTrue);
        live.onDriverNotice?.call(event('foreground', 'assigned'));
        await tester.pump(const Duration(milliseconds: 600));
        await notices.refreshStatus();
        expect(notices.status.activeCount, 1);
        debugPrint('NOTICES_BACKGROUND_READY');
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(seconds: 8)),
        );
        // The runner sends HOME during the wait above. No Firebase or background push is involved.
        live.onDriverNotice?.call(event('background', 'assigned'));
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(seconds: 2)),
        );
        await notices.refreshStatus();
        expect(notices.status.activeCount, 1);
        debugPrint('NOTICES_TAP_READY');
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(seconds: 20)),
        );
        for (var i = 0; i < 30; i++) {
          await tester.pump(const Duration(milliseconds: 200));
          if (find.byType(OrderDetailsPage).evaluate().isNotEmpty) break;
        }
        expect(find.byType(OrderDetailsPage), findsOneWidget);
        expect(tester.takeException(), isNull);
        // Changing account removes only operational notices and rejects stale intents.
        notices.updateScope(null);
        await notices.refreshStatus();
        expect(notices.status.activeCount, 0);
        debugPrint('NOTICES_QA_PASSED');
      } finally {
        session.dispose();
        await source.controller.close();
      }
    },
  );
}
