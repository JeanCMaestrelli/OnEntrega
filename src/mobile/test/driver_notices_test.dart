import 'dart:async';
import 'dart:convert';

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/data/android_notices.dart';
import 'package:onentrega_driver/data/driver_notice.dart';
import 'package:onentrega_driver/driver_notices.dart';
import 'package:onentrega_driver/location_tracker.dart';
import 'package:onentrega_driver/notification_settings_dialog.dart';
import 'package:onentrega_driver/session.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/order_details_page.dart';

import 'delivery_route_test.dart' as route;

import 'access_test.dart' as access;
import 'delivery_test.dart' as delivery;
import 'location_tracker_test.dart' as gps;

final noticeTime = DateTime.utc(2026, 12, 9, 20);
DriverNotice notice({
  String id = 'event',
  String kind = 'assigned',
  TrackingScope scope = gps.scopeA,
  DateTime? at,
}) => DriverNotice(
  id: id,
  tenantId: scope.companyId,
  unitId: scope.branchId,
  shiftId: scope.shiftId,
  recipientUserId: scope.userId,
  kind: kind,
  createdAt: at ?? noticeTime,
  orderId: kind == 'itinerary_reordered' ? null : 'order',
  orderNumber: kind == 'itinerary_reordered' ? null : 6,
  dispatchId: kind == 'itinerary_reordered' ? null : 'trip',
);

class FakeNoticePlatform extends NoticePlatform {
  bool allowed = true, enabled = true, fail = false;
  final shown = <DriverNotice>[];
  String? scope;
  DriverNotice? initialTap;
  Completer<bool>? pending;
  NoticeStatus get current =>
      NoticeStatus(supported: true, allowed: allowed, enabled: enabled);
  @override
  Future<NoticeStatus> initialize() async {
    if (initialTap != null) onTap?.call(initialTap!);
    return current;
  }

  @override
  Future<NoticeStatus> status() async => current;
  @override
  Future<void> setScope(String? value) async {
    scope = value;
  }

  @override
  Future<bool> show(DriverNotice n) async {
    if (fail) throw StateError('Native unavailable');
    shown.add(n);
    return pending == null ? allowed && enabled : await pending!.future;
  }

  @override
  Future<NoticeStatus> requestPermission() async => current;
  @override
  Future<NoticeStatus> setEnabled(bool value) async {
    enabled = value;
    return current;
  }

  @override
  Future<void> openSettings() async {}
  @override
  void dispose() {}
}

class NoticeGateway extends delivery.DeliveryGateway {
  int reads = 0;
  @override
  Future<OperationAccess> loadOperation(
    String companyId,
    String branchId, {
    int ordersPage = 1,
  }) async {
    reads++;
    return super.loadOperation(companyId, branchId, ordersPage: ordersPage);
  }
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  test('payload whitelist and typed identifiers reject malformed events without customer data', () {
    final n = notice();
    expect(DriverNotice.parse(n.toJson())!.body, contains('#000006'));
    expect(DriverNotice.parse({...n.toJson(), 'kind': 'open_url'}), isNull);
    expect(DriverNotice.parse({...n.toJson(), 'orderNumber': '6'}), isNull);
    expect(
      DriverNotice.parse({
        ...n.toJson(),
        'kind': 'itinerary_reordered',
        'orderNumber': {},
      }),
      isNull,
    );
    expect(DriverNotice.parse({...n.toJson(), 'tenantId': '../other'}), isNull);
    expect(DriverNotice.parse({...n.toJson(), 'createdAt': 'invalid'}), isNull);
    expect(n.toJson().keys, isNot(contains('customerName')));
  });
  test(
    'scope, deduplication, time window and logout fence incoming notices',
    () async {
      final platform = FakeNoticePlatform();
      final notices = DriverNotices(platform, now: () => noticeTime);
      await notices.initialize();
      notices.updateScope(gps.scopeA);
      expect(notices.receive(notice(scope: gps.scopeB)), isFalse);
      expect(
        notices.receive(
          notice(at: noticeTime.subtract(const Duration(minutes: 6))),
        ),
        isFalse,
      );
      expect(
        notices.receive(notice(at: noticeTime.add(const Duration(minutes: 1)))),
        isFalse,
      );
      expect(notices.receive(notice()), isTrue);
      expect(notices.receive(notice()), isFalse);
      await notices.refreshStatus();
      expect(platform.shown, hasLength(1));
      expect(notices.displayedNatively, isTrue);
      notices.updateScope(null);
      await notices.refreshStatus();
      expect(platform.scope, isNull);
      platform.onTap?.call(notice());
      expect(notices.target, isNull);
      notices.dispose();
    },
  );
  test('queued native display and tap cannot cross an account change; cold tap waits for scope', () async {
    final platform = FakeNoticePlatform()..initialTap = notice();
    final notices = DriverNotices(platform, now: () => noticeTime);
    await notices.initialize();
    expect(notices.target, isNull);
    notices.updateScope(gps.scopeA);
    expect(notices.takeTarget()!.id, 'event');
    platform.pending = Completer();
    notices.receive(notice(id: 'pending'));
    await Future<void>.delayed(Duration.zero);
    notices.updateScope(gps.scopeB);
    platform.pending!.complete(true);
    await notices.refreshStatus();
    expect(notices.latest, isNull);
    expect(notices.target, isNull);
    platform.onTap?.call(notice());
    expect(notices.target, isNull);
    notices.dispose();
  });
  test('native failure leaves an in-app notice and a denied permission can be retried explicitly', () async {
    final platform = FakeNoticePlatform()
      ..fail = true
      ..allowed = false;
    final notices = DriverNotices(platform, now: () => noticeTime);
    await notices.initialize();
    notices.updateScope(gps.scopeA);
    notices.receive(notice());
    await notices.refreshStatus();
    expect(notices.latest, isNotNull);
    expect(notices.displayedNatively, isFalse);
    await notices.activate();
    expect(notices.error, contains('Permita'));
    platform.allowed = true;
    await notices.activate();
    expect(notices.status.canNotify, isTrue);
    await notices.disable();
    expect(notices.status.canNotify, isFalse);
    notices.dispose();
  });
  test('Android bridge sends only structured local payloads and consumes a native tap', () async {
    final calls = <MethodCall>[];
    final bridge = AndroidNoticePlatform(supported: true);
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(AndroidNoticePlatform.channel, (call) async {
          calls.add(call);
          return call.method == 'show'
              ? true
              : {
                  'supported': true,
                  'enabled': true,
                  'allowed': true,
                  if (call.method == 'initialize')
                    'tap': jsonEncode(notice().toJson()),
                };
        });
    DriverNotice? tap;
    bridge.onTap = (n) => tap = n;
    await bridge.initialize();
    expect(tap!.id, 'event');
    expect(await bridge.show(notice()), isTrue);
    final args = calls.last.arguments as Map;
    expect(args['scope'], notice().scopeKey);
    expect(args['body'], contains('#000006'));
    expect(jsonDecode(args['payload'] as String), isNot(contains('token')));
    bridge.dispose();
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(AndroidNoticePlatform.channel, null);
  });
  testWidgets(
    'SignalR events coalesce operation refreshes and wrong-user notices never refresh',
    (tester) async {
      final gateway = NoticeGateway(),
          live = gps.FakeLiveLocation(),
          source = gps.FakeLocations();
      final notices = DriverNotices(
        FakeNoticePlatform(),
        now: () => noticeTime,
      );
      final session = DriverSession(
        gateway,
        local: delivery.LocalMemory(),
        liveLocations: live,
        locations: source,
        notifications: notices,
      );
      await notices.initialize();
      await session.signIn('41900000001', 'test-only');
      await session.selectCompany(access.a);
      await session.selectBranch(session.access!.branches.single);
      await tester.pump();
      final scope = live.scope!;
      final reads = gateway.reads;
      live.onDriverNotice?.call(notice(scope: gps.scopeB));
      await tester.pump(const Duration(seconds: 1));
      expect(gateway.reads, reads);
      live.onDriverNotice?.call(notice(scope: scope));
      live.onItineraryChanged?.call();
      await tester.pump(const Duration(milliseconds: 350));
      await tester.pump();
      expect(gateway.reads, reads + 1);
      expect(session.offline, isFalse);
      live.onDriverNotice?.call(notice(scope: scope));
      await tester.pump(const Duration(seconds: 1));
      expect(gateway.reads, reads + 1);
      session.dispose();
      await source.controller.close();
    },
  );
  testWidgets(
    'successive notice taps open current details without waiting for the previous page to close',
    (tester) async {
      final platform = FakeNoticePlatform();
      final service = DriverNotices(platform, now: () => noticeTime);
      await service.initialize();
      final live = gps.FakeLiveLocation(), source = gps.FakeLocations();
      final session = await route.prepare(
        route.RouteGateway(),
        source,
        () => noticeTime,
        notifications: service,
        live: live,
      );
      await tester.pumpWidget(DriverApp(session: session));
      service.open(notice(scope: live.scope!));
      await tester.pumpAndSettle();
      expect(find.byType(OrderDetailsPage), findsOneWidget);
      service.open(notice(id: 'second', scope: live.scope!));
      await tester.pumpAndSettle();
      expect(
        find.byType(OrderDetailsPage, skipOffstage: false),
        findsNWidgets(2),
      );
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
      await source.controller.close();
    },
  );
  testWidgets('settings fits a phone and back preserves the dialog', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(360, 740);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    final platform = FakeNoticePlatform()..allowed = false;
    final service = DriverNotices(platform);
    await service.initialize();
    await tester.pumpWidget(
      MaterialApp(
        home: Builder(
          builder: (context) => Scaffold(
            body: TextButton(
              onPressed: () => showNotificationSettings(context, service),
              child: const Text('Avisos'),
            ),
          ),
        ),
      ),
    );
    await tester.tap(find.text('Avisos'));
    await tester.pumpAndSettle();
    expect(find.text('Avisos da Operação'), findsOneWidget);
    expect(tester.takeException(), isNull);
    await tester.binding.handlePopRoute();
    await tester.pumpAndSettle();
    expect(find.byType(NotificationSettingsDialog), findsOneWidget);
    await tester.ensureVisible(find.text('Ativar Avisos'));
    await tester.tap(find.text('Ativar Avisos'));
    await tester.pumpAndSettle();
    expect(
      find.textContaining('Permita as notificações nas configurações'),
      findsOneWidget,
    );
    await tester.tap(find.text('Cancelar'));
    await tester.pumpAndSettle();
    expect(find.byType(NotificationSettingsDialog), findsNothing);
    service.dispose();
  });
}
