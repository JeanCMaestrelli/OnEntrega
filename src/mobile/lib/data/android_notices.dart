import 'dart:convert';
import 'dart:io';

import 'package:flutter/services.dart';

import '../driver_notices.dart';
import 'driver_notice.dart';

class AndroidNoticePlatform extends NoticePlatform {
  AndroidNoticePlatform({bool? supported})
    : supported = supported ?? Platform.isAndroid;
  final bool supported;
  static const channel = MethodChannel('com.onentrega/driver_notices');
  NoticeStatus _status(Object? value) {
    final map = value is Map ? value : const {};
    return NoticeStatus(
      supported: map['supported'] == true,
      enabled: map['enabled'] != false,
      allowed: map['allowed'] == true,
      channelAllowed: map['channelAllowed'] != false,
      activeCount: map['activeCount'] is int ? map['activeCount'] as int : 0,
    );
  }

  void _tap(Object? value) {
    try {
      final notice = DriverNotice.parse(
        value is String ? jsonDecode(value) : value,
      );
      if (notice != null) onTap?.call(notice);
    } catch (_) {
      /* A stale or malformed tap never opens another operation. */
    }
  }

  @override
  Future<NoticeStatus> initialize() async {
    if (!supported) return const NoticeStatus();
    channel.setMethodCallHandler((call) async {
      if (call.method == 'noticeTapped') _tap(call.arguments);
    });
    final result = await channel.invokeMapMethod<String, dynamic>('initialize');
    if (result?['tap'] != null) _tap(result!['tap']);
    return _status(result);
  }

  @override
  Future<NoticeStatus> status() async => supported
      ? _status(await channel.invokeMethod('status'))
      : const NoticeStatus();
  @override
  Future<void> setScope(String? scope) async {
    if (supported) {
      await channel.invokeMethod<void>('setScope', {'scope': scope});
    }
  }

  @override
  Future<bool> show(DriverNotice notice) async =>
      supported &&
      await channel.invokeMethod<bool>('show', {
            'scope': notice.scopeKey,
            'key': notice.orderId ?? 'itinerary',
            'payload': jsonEncode(notice.toJson()),
            'title': notice.title,
            'body': notice.body,
          }) ==
          true;
  @override
  Future<NoticeStatus> requestPermission() async => supported
      ? _status(await channel.invokeMethod('requestPermission'))
      : const NoticeStatus();
  @override
  Future<NoticeStatus> setEnabled(bool value) async => supported
      ? _status(await channel.invokeMethod('setEnabled', {'enabled': value}))
      : const NoticeStatus();
  @override
  Future<void> openSettings() async {
    if (supported) await channel.invokeMethod<void>('openSettings');
  }

  @override
  void dispose() {
    if (supported) channel.setMethodCallHandler(null);
  }
}
