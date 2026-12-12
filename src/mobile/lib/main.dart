import 'dart:async';

import 'package:material_ui/material_ui.dart';

import 'app.dart';
import 'data/driver_api.dart';
import 'data/json_transport.dart';
import 'data/secure_session_store.dart';
import 'data/delivery_store.dart';
import 'session.dart';
import 'data/gps_location_source.dart';
import 'data/location_live.dart';
import 'data/android_notices.dart';
import 'driver_notices.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  final transport = IoJsonTransport.fromEnvironment();
  final api = DriverApi(
    transport,
    storage: SecureSessionStore(transport.origin),
  );
  final notifications = DriverNotices(AndroidNoticePlatform());
  final session = DriverSession(
    api,
    local: SecureDeliveryStore(transport.origin),
    locations: GpsLocationSource(),
    liveLocations: SignalRLocationChannel(transport, api),
    notifications: notifications,
  );
  unawaited(notifications.initialize());
  unawaited(session.restoreSavedAccess());
  runApp(DriverApp(session: session));
}
