import 'package:flutter_test/flutter_test.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';
import 'package:onentrega_driver/data/location_live.dart';
import 'package:onentrega_driver/location_tracker.dart';

import 'support/memory_session_store.dart';

void main() {
  const enabled = bool.fromEnvironment('TEST_REAL_API');
  test(
    'Real .NET remembered access renews and keeps tenant isolation',
    () async {
      final storage = MemorySessionStore();
      final first = DriverApi(
        IoJsonTransport.fromEnvironment(),
        storage: storage,
      );
      final person = await first.signIn(
        '41900000001',
        'Test-Only-Strong-Password-2026!',
        remember: true,
      );
      final previousExpiry = storage.saved!.expiresAt;
      first.clearSession();
      final restored = DriverApi(
        IoJsonTransport.fromEnvironment(),
        storage: storage,
        now: () => DateTime.now().add(const Duration(hours: 2)),
      );
      final other = DriverApi(IoJsonTransport.fromEnvironment());
      try {
        final again = await restored.restoreSession();
        expect(again!.id, person.id);
        expect(again.companies.single.id, person.companies.single.id);
        expect(storage.saved!.expiresAt.isAfter(previousExpiry), isTrue);
        expect(
          (await restored.loadCompany(again.companies.single.id)).branches,
          hasLength(1),
        );
        final otherPerson = await other.signIn(
          '41900000002',
          'Test-Only-Strong-Password-2026!',
        );
        expect(
          otherPerson.companies.single.id,
          isNot(again.companies.single.id),
        );
        await expectLater(
          restored.loadCompany(otherPerson.companies.single.id),
          throwsA(isA<ApiFailure>().having((f) => f.status, 'status', 404)),
        );
        await restored.forgetSession();
        expect(storage.saved, isNull);
        expect(await restored.restoreSession(), isNull);
      } finally {
        other.clearSession();
        await restored.forgetSession();
      }
    },
    skip: !enabled,
  );
  test(
    'Real .NET login, company/branch access, and cross-company denial',
    () async {
      // Only the temporary BrowserHost fixture has these test-only accounts.
      const password = 'Test-Only-Strong-Password-2026!';
      final transportA = IoJsonTransport.fromEnvironment();
      final a = DriverApi(transportA);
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
          final live = SignalRLocationChannel(transportA, a);
          try {
            final scope = (
              userId: personA.id,
              companyId: companyA,
              branchId: branchA.id,
              shiftId: opened.id,
            );
            live.updateScope(scope);
            for (var i = 0; i < 100 && !live.connected; i++) {
              await Future<void>.delayed(const Duration(milliseconds: 100));
            }
            expect(
              live.connected,
              isTrue,
              reason: 'Native TLS/Bearer SignalR handshake',
            );
            final captured = DateTime.now().toUtc();
            await live.send(
              scope,
              DriverFix(-25.4, -49.2, 8, captured, mocked: true),
            );
            await live.send(
              scope,
              DriverFix(
                -25.41,
                -49.21,
                8,
                captured.add(const Duration(milliseconds: 10)),
                mocked: true,
              ),
            );
            final snapshot = await transportA.send(
              'GET',
              '/api/v1/tenants/$companyA/operation-map',
              headers: {
                'Authorization': 'Bearer ${await a.locationAccessToken()}',
              },
            );
            expect(snapshot.status, 200);
            expect(
              (snapshot.body['drivers'] as List).single['position']['latitude'],
              -25.41,
            );
            expect(
              (await a.loadOperation(companyA, branchA.id)).shift!.version,
              opened.version,
            );
            live.updateScope(null);
            expect(live.connected, isFalse);
          } finally {
            live.dispose();
          }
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
