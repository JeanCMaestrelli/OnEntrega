import 'dart:async';

import 'package:flutter/foundation.dart';

import 'data/driver_notice.dart';
import 'location_tracker.dart';

class NoticeStatus {
  const NoticeStatus({
    this.supported = false,
    this.enabled = true,
    this.allowed = false,
    this.channelAllowed = true,
    this.activeCount = 0,
  });
  final bool supported, enabled, allowed, channelAllowed;
  final int activeCount;
  bool get canNotify => supported && enabled && allowed && channelAllowed;
}

abstract class NoticePlatform {
  void Function(DriverNotice)? onTap;
  Future<NoticeStatus> initialize();
  Future<NoticeStatus> status();
  Future<void> setScope(String? scope);
  Future<bool> show(DriverNotice notice);
  Future<NoticeStatus> requestPermission();
  Future<NoticeStatus> setEnabled(bool value);
  Future<void> openSettings();
  void dispose();
}

class DriverNotices extends ChangeNotifier {
  DriverNotices(this.platform, {DateTime Function()? now})
    : now = now ?? DateTime.now;
  final NoticePlatform platform;
  final DateTime Function() now;
  final _seen = <String>{};
  Future<void> _tasks = Future.value();
  bool _disposed = false, _scopeKnown = false, busy = false;
  String? _scope;
  DriverNotice? _pendingTap, target, latest;
  bool displayedNatively = false;
  NoticeStatus status = const NoticeStatus();
  String? error;
  String? get scopeKey => _scope;
  Future<void> _enqueue(Future<void> Function() action) {
    final task = _tasks.then((_) async {
      if (!_disposed) await action();
    });
    _tasks = task.catchError((Object _) {
      if (!_disposed) {
        error = 'Não foi possível atualizar os avisos do Android.';
        notifyListeners();
      }
    });
    return _tasks;
  }

  Future<void> initialize() {
    platform.onTap = _tap;
    return _enqueue(() async {
      status = await platform.initialize();
      if (!_disposed) notifyListeners();
    });
  }

  void updateScope(TrackingScope? scope) {
    final key = scope == null
        ? null
        : '${scope.userId}/${scope.companyId}/${scope.branchId}/${scope.shiftId}';
    if (_scopeKnown && key == _scope) return;
    _scopeKnown = true;
    _scope = key;
    _seen.clear();
    latest = null;
    target = null;
    unawaited(_enqueue(() => platform.setScope(key)));
    final tap = _pendingTap;
    _pendingTap = null;
    if (tap != null && tap.scopeKey == key) _tap(tap);
  }

  bool matches(DriverNotice notice) =>
      !_disposed && _scope != null && notice.scopeKey == _scope;
  bool receive(DriverNotice notice) {
    final age = now().difference(notice.createdAt);
    if (!matches(notice) ||
        age > const Duration(minutes: 5) ||
        age < const Duration(seconds: -30) ||
        !_seen.add(notice.key)) {
      return false;
    }
    if (_seen.length > 200) _seen.remove(_seen.first);
    unawaited(
      _enqueue(() async {
        if (!matches(notice)) return;
        bool shown = false;
        try {
          shown = await platform.show(notice);
        } catch (_) {
          error = 'O aviso chegou, mas não foi possível exibi-lo no Android.';
        }
        if (matches(notice)) {
          latest = notice;
          displayedNatively = shown;
          notifyListeners();
        }
      }),
    );
    return true;
  }

  void _tap(DriverNotice notice) {
    final age = now().difference(notice.createdAt);
    if (_disposed ||
        age > const Duration(hours: 24) ||
        age < const Duration(seconds: -30)) {
      return;
    }
    if (!_scopeKnown) {
      _pendingTap = notice;
      return;
    }
    if (matches(notice)) {
      target = notice;
      notifyListeners();
    }
  }

  void open(DriverNotice notice) => _tap(notice);
  DriverNotice? takeTarget() {
    final value = target;
    target = null;
    return value;
  }

  Future<void> refreshStatus() => _enqueue(() async {
    status = await platform.status();
    if (!_disposed) notifyListeners();
  });
  Future<void> activate() => _configure(() async {
    status = await platform.requestPermission();
    if (status.allowed) status = await platform.setEnabled(true);
    if (!status.allowed) {
      error = 'Permita as notificações nas configurações do Android para receber som e avisos.';
    } else if (!status.channelAllowed) {
      error = 'O canal Avisos da Operação está bloqueado nas configurações do Android.';
    }
  });
  Future<void> disable() => _configure(() async {
    status = await platform.setEnabled(false);
  });
  Future<void> _configure(Future<void> Function() action) async {
    if (busy || _disposed) return;
    busy = true;
    error = null;
    notifyListeners();
    await _enqueue(action);
    if (!_disposed) {
      busy = false;
      notifyListeners();
    }
  }

  Future<void> openSettings() => _enqueue(platform.openSettings);
  @override
  void dispose() {
    _disposed = true;
    platform.onTap = null;
    platform.dispose();
    super.dispose();
  }
}
