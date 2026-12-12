import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:onentrega_driver/location_tracker.dart';

class FakeLocations implements LocationSource {
  final controller = StreamController<DriverFix>.broadcast(sync: true);
  bool permitted = true;
  Completer<bool>? permission;
  int subscriptions = 0;
  @override
  Future<bool> ready({required bool requestPermission}) async =>
      permission == null ? permitted : await permission!.future;
  @override
  Stream<DriverFix> fixes() {
    subscriptions++;
    return controller.stream;
  }
}

class FakeLiveLocation extends LiveLocationChannel {
  bool available = true;
  TrackingScope? scope;
  final sent = <DriverFix>[];
  Completer<void>? pending;
  bool failSend = false;
  @override
  bool get connected => available && scope != null;
  @override
  void updateScope(TrackingScope? value) {
    scope = value;
  }

  void reconnect() {
    available = true;
    notifyListeners();
  }

  @override
  Future<void> send(TrackingScope scope, DriverFix fix) async {
    expect(scope, this.scope);
    sent.add(fix);
    if (pending != null) await pending!.future;
    if (failSend) {
      available = false;
      throw StateError('Connection lost');
    }
  }
}

const scopeA = (
  userId: 'user-a',
  companyId: 'company-a',
  branchId: 'branch-a',
  shiftId: 'shift-a',
);
const scopeB = (
  userId: 'user-b',
  companyId: 'company-b',
  branchId: 'branch-b',
  shiftId: 'shift-b',
);
Future<void> settle() => Future<void>.delayed(Duration.zero);

void main() {
  test(
    'each fresh GPS reading goes live without the ten-second HTTP delay',
    () async {
      var now = DateTime.utc(2026, 12, 7);
      final source = FakeLocations(), live = FakeLiveLocation();
      var http = 0;
      final tracker = DriverLocationTracker(
        source,
        live: live,
        now: () => now,
        send: (_, _) async {
          http++;
        },
      );
      tracker.updateScope(scopeA);
      await settle();
      source.controller.add(DriverFix(-25, -49, 8, now));
      await settle();
      now = now.add(const Duration(seconds: 2));
      source.controller.add(DriverFix(-25.01, -49, 8, now));
      await settle();
      expect(live.sent, hasLength(2));
      expect(http, 0);
      await tracker.upload();
      expect(live.sent, hasLength(2));
      expect(tracker.message, contains('em tempo real'));
      tracker.dispose();
      await source.controller.close();
    },
  );
  test('a lost live connection uses HTTP at ten seconds then resumes live with the latest fix', () async {
    var now = DateTime.utc(2026, 12, 7);
    final source = FakeLocations(), live = FakeLiveLocation()..failSend = true;
    final http = <DriverFix>[];
    final tracker = DriverLocationTracker(
      source,
      live: live,
      now: () => now,
      send: (_, fix) async {
        http.add(fix);
      },
    );
    tracker.updateScope(scopeA);
    await settle();
    source.controller.add(DriverFix(-25, -49, 8, now));
    await settle();
    expect(http, hasLength(1));
    now = now.add(const Duration(seconds: 2));
    source.controller.add(DriverFix(-25.01, -49, 8, now));
    await settle();
    expect(http, hasLength(1));
    now = now.add(const Duration(seconds: 8));
    await tracker.upload();
    expect(http.last.latitude, -25.01);
    now = now.add(const Duration(seconds: 2));
    source.controller.add(DriverFix(-25.02, -49, 8, now));
    await settle();
    live.failSend = false;
    live.reconnect();
    await settle();
    expect(live.sent.last.latitude, -25.02);
    expect(http, hasLength(2));
    tracker.updateScope(null);
    await settle();
    expect(live.scope, isNull);
    tracker.dispose();
    await source.controller.close();
  });
  test('slow acknowledgements coalesce newer fixes and cannot cross a changed shift', () async {
    var now = DateTime.utc(2026, 12, 7);
    final source = FakeLocations(),
        live = FakeLiveLocation()..pending = Completer<void>();
    final tracker = DriverLocationTracker(
      source,
      live: live,
      now: () => now,
      send: (_, _) async => fail('No HTTP while the live channel acknowledges'),
    );
    tracker.updateScope(scopeA);
    await settle();
    source.controller.add(DriverFix(-25, -49, 8, now));
    await settle();
    for (var i = 1; i <= 3; i++) {
      now = now.add(const Duration(seconds: 2));
      source.controller.add(DriverFix(-25 - i / 100, -49, 8, now));
      await settle();
    }
    live.pending!.complete();
    live.pending = null;
    await settle();
    await settle();
    expect(live.sent, hasLength(2));
    expect(live.sent.last.latitude, -25.03);
    live.pending = Completer<void>();
    now = now.add(const Duration(seconds: 2));
    source.controller.add(DriverFix(-25.04, -49, 8, now));
    await settle();
    tracker.updateScope(scopeB);
    await settle();
    live.pending!.complete();
    live.pending = null;
    await settle();
    expect(tracker.lastSent, isNull);
    expect(live.scope, scopeB);
    expect(live.sent, hasLength(3));
    tracker.dispose();
    await source.controller.close();
  });
  test('tracking only sends fresh valid fixes, throttles bursts and keeps the newest sample', () async {
    var now = DateTime.utc(2026, 12, 5, 20);
    final source = FakeLocations(), sent = <DriverFix>[];
    final tracker = DriverLocationTracker(
      source,
      now: () => now,
      send: (scope, fix) async {
        expect(scope, scopeA);
        sent.add(fix);
      },
    );
    tracker.updateScope(scopeA);
    await settle();
    source.controller.add(DriverFix(91, 0, 10, now));
    source.controller.add(
      DriverFix(-25, -49, 10, now.subtract(const Duration(minutes: 3))),
    );
    expect(sent, isEmpty);
    source.controller.add(DriverFix(-25, -49, 10, now));
    await settle();
    source.controller.add(
      DriverFix(-25.1, -49.1, 10, now.add(const Duration(seconds: 1))),
    );
    await settle();
    source.controller.add(
      DriverFix(-25.2, -49.2, 10, now.subtract(const Duration(seconds: 1))),
    );
    await settle();
    expect(sent, hasLength(1));
    now = now.add(const Duration(seconds: 9));
    await tracker.upload();
    expect(sent, hasLength(1));
    now = now.add(const Duration(seconds: 1));
    await tracker.upload();
    expect(sent, hasLength(2));
    expect(sent.last.latitude, -25.1);
    now = now.add(const Duration(minutes: 3));
    await tracker.upload();
    expect(sent, hasLength(2));
    tracker.dispose();
    await source.controller.close();
  });
  testWidgets('failed GPS uploads retry after ten seconds with a recent fix', (
    tester,
  ) async {
    var now = DateTime.utc(2026, 12, 6);
    final source = FakeLocations();
    var attempts = 0;
    final tracker = DriverLocationTracker(
      source,
      now: () => now,
      send: (_, _) async {
        attempts++;
        throw StateError('offline');
      },
    );
    tracker.updateScope(scopeA);
    await tester.pump();
    source.controller.add(DriverFix(-25, -49, 10, now));
    await tester.pump();
    expect(attempts, 1);
    expect(tracker.message, contains('10s'));
    now = now.add(const Duration(seconds: 9));
    await tester.pump(const Duration(seconds: 9));
    expect(attempts, 1);
    now = now.add(const Duration(seconds: 1));
    await tester.pump(const Duration(seconds: 1));
    expect(attempts, 2);
    tracker.dispose();
    await source.controller.close();
  });
  test('changing tenant or ending shift discards captured positions', () async {
    final now = DateTime.now().toUtc(),
        source = FakeLocations(),
        sent = <TrackingScope>[];
    final tracker = DriverLocationTracker(
      source,
      send: (scope, fix) async => sent.add(scope),
    );
    tracker.updateScope(scopeA);
    await settle();
    source.controller.add(DriverFix(-25, -49, 10, now));
    await settle();
    tracker.updateScope(scopeB);
    await settle();
    await tracker.upload();
    expect(sent, [scopeA]);
    tracker.updateScope(null);
    await settle();
    source.controller.add(DriverFix(-25, -49, 10, now));
    await settle();
    expect(tracker.active, false);
    expect(sent, [scopeA]);
    tracker.dispose();
    await source.controller.close();
  });
  test(
    'a delayed permission reply cannot start tracking after logout',
    () async {
      final source = FakeLocations()..permission = Completer<bool>();
      final tracker = DriverLocationTracker(
        source,
        send: (_, _) async => fail('No upload after logout'),
      );
      tracker.updateScope(scopeA);
      tracker.updateScope(null);
      source.permission!.complete(true);
      await settle();
      expect(source.subscriptions, 0);
      expect(tracker.active, false);
      tracker.dispose();
      await source.controller.close();
    },
  );
  test('API failure does not queue stale GPS for later replay', () async {
    var now = DateTime.now().toUtc();
    final source = FakeLocations();
    var attempts = 0;
    final tracker = DriverLocationTracker(
      source,
      now: () => now,
      send: (_, _) async {
        attempts++;
        throw StateError('offline');
      },
    );
    tracker.updateScope(scopeA);
    await settle();
    source.controller.add(DriverFix(-25, -49, 10, now));
    await settle();
    expect(tracker.message, contains('Nova tentativa'));
    now = now.add(const Duration(minutes: 3));
    await tracker.upload();
    expect(attempts, 1);
    tracker.dispose();
    await source.controller.close();
  });
}
