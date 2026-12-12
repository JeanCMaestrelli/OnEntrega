import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/data/delivery_store.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/session.dart';
import 'package:onentrega_driver/vehicle_icon.dart';

import 'access_test.dart' as fixtures;

Future<void> prepare(
  DriverSession session,
  fixtures.FakeGateway gateway,
) async {
  await session.signIn('41900000001', 'test-only');
  final pending = session.selectCompany(fixtures.a);
  gateway.pending['a']!.complete(
    CompanyAccess(
      CompanyScope(
        companyId: 'a',
        allBranches: true,
        branchIds: [],
        permissions: ['units.read', 'shifts.operate'],
      ),
      fixtures.access('a').branches,
    ),
  );
  await pending;
  await session.selectBranch(session.access!.branches.single);
}

void main() {
  for (final type in ['motorcycle', 'pickup', 'other']) {
    test(
      'Vehicle type $type survives API decoding and offline shift cache',
      () {
        final vehicle = ShiftVehicle.fromJson({
          'id': 'v',
          'name': 'NOME LIVRE',
          'plate': 'ABC1D23',
          'type': type,
        });
        expect(vehicle.type, type);
        final shift = OperationalShift.fromJson({
          'id': 's',
          'unitId': 'a-1',
          'unitName': 'BASE',
          'vehicleName': 'NOME LIVRE',
          'vehiclePlate': 'ABC1D23',
          'vehicleType': type,
          'status': 'open',
          'openedAt': '2026-12-06T12:00:00Z',
          'version': 1,
        });
        final restored = readOperation(
          cacheOperation(OperationAccess(null, shift, const [])),
        );
        expect(restored.shift!.vehicleType, type);
      },
    );
  }
  test('Older cached data uses the generic vehicle instead of guessing from its name', () {
    expect(
      ShiftVehicle.fromJson({'id': 'v', 'name': 'MOTO', 'plate': 'ABC1D23'})
          .type,
      'other',
    );
  });
  for (final type in ['motorcycle', 'pickup']) {
    testWidgets(
      'The selected $type icon follows the vehicle into the open shift',
      (tester) async {
        final gateway = fixtures.FakeGateway();
        final session = DriverSession(gateway);
        await prepare(session, gateway);
        gateway.operation = OperationAccess(null, null, [
          ShiftVehicle('v', 'NOME LIVRE', 'ABC1D23', type: type),
        ]);
        await session.refreshOperation();
        await tester.pumpWidget(DriverApp(session: session));
        await tester.ensureVisible(
          find.byType(DropdownButtonFormField<String>),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.byType(DropdownButtonFormField<String>));
        await tester.pumpAndSettle();
        expect(
          tester
              .widgetList<VehicleIcon>(find.byType(VehicleIcon))
              .any((icon) => icon.type == type),
          isTrue,
        );
        await tester.tap(find.text('NOME LIVRE · ABC1D23').last);
        await tester.pumpAndSettle();
        await tester.ensureVisible(find.text('Abrir Turno'));
        await tester.tap(find.text('Abrir Turno'));
        await tester.pumpAndSettle();
        expect(session.visibleOperation!.shift!.vehicleType, type);
        expect(
          tester.widgetList<VehicleIcon>(find.byType(VehicleIcon)).single.type,
          type,
        );
        expect(tester.takeException(), isNull);
        await tester.pumpWidget(const SizedBox.shrink());
        session.dispose();
      },
    );
  }
}
