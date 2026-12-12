import 'dart:async';
import 'dart:io';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:onentrega_driver/app.dart';
import 'package:onentrega_driver/data/driver_api.dart';
import 'package:onentrega_driver/data/json_transport.dart';
import 'package:onentrega_driver/data/models.dart';
import 'package:onentrega_driver/data/secure_session_store.dart';
import 'package:onentrega_driver/data/session_store.dart';
import 'package:onentrega_driver/session.dart';

import 'support/memory_session_store.dart';

final clock = DateTime.utc(2026, 11, 28, 15);
Json tokens([String suffix = '1']) => {
  'accessToken': 'access-$suffix',
  'refreshToken': 'refresh-$suffix',
  'expiresIn': 3600,
};
Json identity({String id = 'user', String company = 'a'}) => {
  'id': id,
  'name': 'ENTREGADOR TESTE',
  'phoneNumber': '41900000001',
  'isPlatformAdmin': false,
  'tenants': [
    {'id': company, 'name': 'EMPRESA $company', 'isActive': true},
  ],
};
SavedLogin savedLogin({bool expired = false}) => SavedLogin(
  userId: 'user',
  phone: '41900000001',
  accessToken: 'access-1',
  refreshToken: 'refresh-1',
  expiresAt: clock.add(Duration(hours: expired ? -1 : 1)),
);

typedef Request = ({String path, Json? body, Map<String, String> headers});

class SessionTransport implements JsonTransport {
  SessionTransport(this.handle);
  final FutureOr<JsonReply> Function(Request) handle;
  final calls = <Request>[];
  @override
  void clearCookies() {}
  @override
  Future<JsonReply> send(
    String method,
    String path, {
    Json? body,
    Map<String, String> headers = const {},
    Duration timeout = const Duration(seconds: 25),
  }) async {
    final call = (path: path, body: body, headers: headers);
    calls.add(call);
    return await handle(call);
  }
}

SessionTransport loginTransport() => SessionTransport((request) {
  if (request.path.endsWith('/csrf')) {
    return const JsonReply(200, {'token': 'csrf'});
  }
  if (request.path.contains('/company-login')) return JsonReply(200, tokens());
  if (request.path.endsWith('/me')) return JsonReply(200, identity());
  throw StateError('Unexpected path ${request.path}');
});
DriverApi api(SessionTransport transport, MemorySessionStore storage) =>
    DriverApi(transport, storage: storage, now: () => clock);

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  test(
    'Remembers tokens without password and restores fresh company permissions',
    () async {
      final storage = MemorySessionStore();
      final first = api(loginTransport(), storage);
      await first.signIn('41900000001', 'test-password', remember: true);
      expect(
        storage.saved!.toJson().keys,
        unorderedEquals([
          'version',
          'userId',
          'phone',
          'accessToken',
          'refreshToken',
          'expiresAt',
        ]),
      );
      expect(storage.saved!.toJson().values, isNot(contains('test-password')));
      first.clearSession(); // Process disposal preserves the remembered access.
      final transport = SessionTransport(
        (request) => JsonReply(200, identity(company: 'b')),
      );
      final restored = api(transport, storage);
      final person = await restored.restoreSession();
      expect(person!.companies.single.id, 'b');
      expect(transport.calls.single.path, '/api/v1/me');
      expect(
        transport.calls.single.headers['Authorization'],
        'Bearer access-1',
      );
      await restored.forgetSession();
      expect(storage.saved, isNull);
      expect(await api(transport, storage).restoreSession(), isNull);
    },
  );

  test('Unchecking remember removes the previous saved account', () async {
    final storage = MemorySessionStore()..saved = savedLogin();
    final client = api(loginTransport(), storage);
    await client.signIn('41900000001', 'test-password');
    expect(storage.saved, isNull);
    expect(client.hasRememberedSession, isFalse);
    expect(await api(loginTransport(), storage).restoreSession(), isNull);
  });

  test(
    'Expired session refreshes with anonymous CSRF and persists rotated tokens',
    () async {
      final storage = MemorySessionStore()..saved = savedLogin(expired: true);
      final transport = SessionTransport((request) {
        if (request.path.endsWith('/csrf')) {
          expect(request.headers, isNot(contains('Authorization')));
          return const JsonReply(200, {'token': 'anonymous-csrf'});
        }
        if (request.path.endsWith('/refresh')) {
          expect(request.headers, {'X-CSRF-TOKEN': 'anonymous-csrf'});
          expect(request.body, {'refreshToken': 'refresh-1'});
          return JsonReply(200, tokens('2'));
        }
        expect(request.headers['Authorization'], 'Bearer access-2');
        return JsonReply(200, identity());
      });
      expect((await api(transport, storage).restoreSession())!.id, 'user');
      expect(storage.saved!.refreshToken, 'refresh-2');
      expect(storage.saved!.expiresAt, clock.add(const Duration(hours: 1)));
      expect(transport.calls, hasLength(3));
    },
  );

  test(
    'A rejected access token refreshes once and retries the protected request',
    () async {
      final storage = MemorySessionStore()..saved = savedLogin();
      final transport = SessionTransport((request) {
        if (request.path.endsWith('/csrf')) {
          return const JsonReply(200, {'token': 'csrf'});
        }
        if (request.path.endsWith('/refresh')) {
          return JsonReply(200, tokens('2'));
        }
        return request.headers['Authorization'] == 'Bearer access-1'
            ? const JsonReply(401, null)
            : JsonReply(200, identity());
      });
      expect(await api(transport, storage).restoreSession(), isNotNull);
      expect(
        transport.calls.where((r) => r.path.endsWith('/me')),
        hasLength(2),
      );
    },
  );

  test('Revoked refresh token removes the saved session', () async {
    final storage = MemorySessionStore()..saved = savedLogin(expired: true);
    final transport = SessionTransport(
      (r) => r.path.endsWith('/csrf')
          ? const JsonReply(200, {'token': 'csrf'})
          : const JsonReply(401, null),
    );
    final client = api(transport, storage);
    await expectLater(client.restoreSession(), throwsA(isA<ApiFailure>()));
    expect(storage.saved, isNull);
    expect(client.hasRememberedSession, isFalse);
  });

  test('Account mismatch never restores the saved identity', () async {
    final storage = MemorySessionStore()..saved = savedLogin();
    final transport = SessionTransport(
      (r) => JsonReply(200, identity(id: 'other')),
    );
    await expectLater(
      api(transport, storage).restoreSession(),
      throwsA(isA<ApiFailure>()),
    );
    expect(storage.saved, isNull);
  });

  test(
    'Connection failure preserves tokens for retry without opening an account',
    () async {
      final storage = MemorySessionStore()..saved = savedLogin();
      var online = false;
      final transport = SessionTransport((r) {
        if (!online) throw const SocketException('Offline');
        return JsonReply(200, identity());
      });
      final session = DriverSession(api(transport, storage));
      await session.restoreSavedAccess();
      expect(session.person, isNull);
      expect(session.hasRememberedSession, isTrue);
      expect(storage.saved, isNotNull);
      online = true;
      await session.restoreSavedAccess();
      expect(session.person!.id, 'user');
      session.dispose();
      expect(storage.saved, isNotNull);
    },
  );

  test('Logout discards a delayed restore response', () async {
    final storage = MemorySessionStore()..saved = savedLogin();
    final requested = Completer<void>();
    final response = Completer<JsonReply>();
    final transport = SessionTransport((r) {
      requested.complete();
      return response.future;
    });
    final session = DriverSession(api(transport, storage));
    final restoring = session.restoreSavedAccess();
    await requested.future;
    await session.signOut();
    response.complete(JsonReply(200, identity()));
    await restoring;
    expect(session.person, isNull);
    expect(session.busy, isFalse);
    expect(storage.saved, isNull);
    session.dispose();
  });

  test('Logout waits for a pending write then deletes it', () async {
    final writing = Completer<void>(), release = Completer<void>();
    final storage = MemorySessionStore()
      ..beforeWrite = () async {
        writing.complete();
        await release.future;
      };
    final client = api(loginTransport(), storage);
    final login = expectLater(
      client.signIn('41900000001', 'test', remember: true),
      throwsA(isA<ApiFailure>()),
    );
    await writing.future;
    final logout = client.forgetSession();
    release.complete();
    await login;
    await logout;
    expect(storage.saved, isNull);
  });

  test(
    'Storage write failure does not silently claim to remember the account',
    () async {
      final storage = MemorySessionStore()
        ..beforeWrite = () async => throw StateError('No secure store');
      final client = api(loginTransport(), storage);
      await expectLater(
        client.signIn('41900000001', 'test', remember: true),
        throwsA(isA<ApiFailure>()),
      );
      expect(client.hasRememberedSession, isFalse);
      expect(storage.saved, isNull);
      await client.signIn('41900000001', 'test');
      expect(storage.saved, isNull);
    },
  );

  test('Secure storage isolates servers and rejects corrupt content', () async {
    FlutterSecureStorage.setMockInitialValues({});
    final a = SecureSessionStore('https://api-a.example');
    final b = SecureSessionStore('https://api-b.example');
    await a.write(savedLogin());
    expect(await b.read(), isNull);
    expect((await a.read())!.userId, 'user');
    await a.delete();
    expect(await a.read(), isNull);
    FlutterSecureStorage.setMockInitialValues({
      'onentrega.session.v1.${Uri.encodeComponent('https://api-a.example')}':
          '[]',
    });
    final client = DriverApi(loginTransport(), storage: a, now: () => clock);
    await expectLater(client.restoreSession(), throwsA(isA<ApiFailure>()));
    expect(await a.read(), isNull);
  });

  testWidgets(
    'Remember checkbox controls persistence on a small login screen',
    (tester) async {
      tester.view.physicalSize = const Size(320, 640);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final storage = MemorySessionStore();
      final session = DriverSession(api(loginTransport(), storage));
      await tester.pumpWidget(DriverApp(session: session));
      expect(
        tester
            .widget<CheckboxListTile>(find.byKey(const Key('remember-access')))
            .value,
        isTrue,
      );
      await tester.ensureVisible(find.byKey(const Key('remember-access')));
      await tester.tap(find.byKey(const Key('remember-access')));
      await tester.pumpAndSettle();
      await tester.enterText(find.byKey(const Key('phone')), '41900000001');
      await tester.enterText(find.byKey(const Key('password')), 'test');
      await tester.ensureVisible(find.text('Entrar'));
      await tester.tap(find.text('Entrar'));
      await tester.pumpAndSettle();
      expect(find.text('Escolha a Empresa'), findsOneWidget);
      expect(storage.saved, isNull);
      expect(tester.takeException(), isNull);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );

  testWidgets(
    'Saved access enters without password and failed removal can be retried',
    (tester) async {
      final storage = MemorySessionStore()..saved = savedLogin();
      final session = DriverSession(api(loginTransport(), storage));
      await session.restoreSavedAccess();
      await tester.pumpWidget(DriverApp(session: session));
      expect(find.text('Escolha a Empresa'), findsOneWidget);
      storage.failDelete = true;
      await tester.tap(find.byTooltip('Sair da Conta'));
      await tester.pumpAndSettle();
      expect(find.text('Remover acesso salvo'), findsOneWidget);
      expect(
        tester
            .widget<TextFormField>(find.byKey(const Key('password')))
            .controller!
            .text,
        isEmpty,
      );
      storage.failDelete = false;
      await tester.ensureVisible(find.text('Remover acesso salvo'));
      await tester.tap(find.text('Remover acesso salvo'));
      await tester.pumpAndSettle();
      expect(storage.saved, isNull);
      expect(find.text('Remover acesso salvo'), findsNothing);
      await tester.pumpWidget(const SizedBox.shrink());
      session.dispose();
    },
  );
}
