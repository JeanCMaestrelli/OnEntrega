import 'package:material_ui/material_ui.dart';

import 'app.dart';
import 'data/driver_api.dart';
import 'data/json_transport.dart';
import 'session.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(
    DriverApp(
      session: DriverSession(DriverApi(IoJsonTransport.fromEnvironment())),
    ),
  );
}
