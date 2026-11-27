import 'package:flutter_test/flutter_test.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';

void main() {
  const enabled = bool.fromEnvironment('TEST_REAL_API');
  test(
    'Real .NET login, company/branch access, and cross-company denial',
    () async {
      // Only the temporary BrowserHost fixture has these test-only accounts.
      const password = 'Test-Only-Strong-Password-2026!';
      final a = DriverApi(IoJsonTransport.fromEnvironment());
      final b = DriverApi(IoJsonTransport.fromEnvironment());
      try {
        final personA = await a.signIn('41900000001', password);
        final personB = await b.signIn('41900000002', password);
        expect(personA.companies, hasLength(1));
        expect(personB.companies, hasLength(1));
        final companyA = personA.companies.single.id;
        final companyB = personB.companies.single.id;
        expect(companyA, isNot(companyB));
        expect((await a.loadCompany(companyA)).branches, hasLength(1));
        expect((await b.loadCompany(companyB)).branches, hasLength(1));
        const shifts = bool.fromEnvironment('TEST_REAL_SHIFTS');
        if (shifts) {
          final branchA = (await a.loadCompany(companyA)).branches.single;
          final operation = await a.loadOperation(companyA, branchA.id);
          expect(operation.active, isNull);
          final vehicle = operation.vehicles.single;
          final opened = await a.openShift(
            companyA,
            branchA.id,
            vehicle.id,
            '7b83d2c1-7da1-4f04-bd81-1bb203d4712a',
          );
          expect(opened.status, 'open');
          expect(
            (await a.loadOperation(companyA, branchA.id)).shift!.id,
            opened.id,
          );
          expect((await a.requestClose(companyA, opened)).status, 'closing');
          a.clearSession();
          await a.signIn('41900000001', password);
          expect(
            (await a.loadOperation(companyA, branchA.id)).shift!.status,
            'closing',
          );
          final branchB = (await b.loadCompany(companyB)).branches.single;
          expect((await b.loadOperation(companyB, branchB.id)).active, isNull);
        }
        await expectLater(
          a.loadCompany(companyB),
          throwsA(
            isA<ApiFailure>().having(
              (failure) => failure.status,
              'status',
              404,
            ),
          ),
        );
        expect((await a.loadCompany(companyA)).scope.companyId, companyA);
      } finally {
        a.clearSession();
        b.clearSession();
      }
    },
    skip: !enabled,
  );
}
