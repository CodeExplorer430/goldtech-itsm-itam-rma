import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/main.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

class _TrackingClient extends http.BaseClient {
  int closeCalls = 0;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    return http.StreamedResponse(const Stream.empty(), 204);
  }

  @override
  void close() {
    closeCalls++;
    super.close();
  }
}

void main() {
  group('F-05 — Flutter fail-closed logout & tombstone safety', () {
    test('sha256Hex matches FIPS 180-4 test vectors', () {
      expect(
        sha256Hex(''),
        'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855',
      );
      expect(
        sha256Hex('abc'),
        'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad',
      );
    });

    test('logout() synchronously clears memory and clears storage on offline, timeout, 429, 500, 503, and 401', () async {
      final scenarios = <({
        String label,
        Future<http.Response> Function(http.Request) handler,
        bool expectedRemoteRevoked,
      })>[
        (
          label: 'offline',
          handler: (_) async => throw const SocketException('No route to host'),
          expectedRemoteRevoked: false,
        ),
        (
          label: 'timeout',
          handler: (_) async => throw TimeoutException('Logout timed out'),
          expectedRemoteRevoked: false,
        ),
        (
          label: '429',
          handler: (_) async => http.Response(
            jsonEncode({'title': 'Too Many Requests', 'status': 429, 'code': 'rate_limited'}),
            429,
          ),
          expectedRemoteRevoked: false,
        ),
        (
          label: '500',
          handler: (_) async => http.Response('Internal Server Error', 500),
          expectedRemoteRevoked: false,
        ),
        (
          label: '503',
          handler: (_) async => http.Response('Service Unavailable', 503),
          expectedRemoteRevoked: false,
        ),
        (
          label: '401 already revoked',
          handler: (_) async => http.Response(
            jsonEncode({'title': 'Unauthorized', 'status': 401}),
            401,
          ),
          expectedRemoteRevoked: true,
        ),
      ];

      for (final scenario in scenarios) {
        final storage = MemorySessionStorage(
          token: 'active_bearer_token',
          username: 'mark.technician',
        );
        final logoutGate = Completer<http.Response>();
        final requestStarted = Completer<void>();
        String? capturedAuthHeader;
        final mockClient = MockClient((request) async {
          expect(request.url.path, '/api/v1/auth/logout');
          capturedAuthHeader = request.headers['authorization'];
          if (!requestStarted.isCompleted) {
            requestStarted.complete();
          }
          return logoutGate.future;
        });

        final api = MobileApiService(
          authToken: 'active_bearer_token',
          username: 'mark.technician',
          userId: 'ffffffff-1111-2222-3333-444444444444',
          roles: const ['Technician'],
          client: mockClient,
          sessionStorage: storage,
        );

        final epochBefore = api.sessionEpoch;
        final logoutFuture = api.logout();

        // Synchronous fail-closed guarantee BEFORE network completes
        expect(api.sessionEpoch, epochBefore + 1, reason: scenario.label);
        expect(api.isAuthenticated, isFalse, reason: scenario.label);
        expect(api.authToken, isNull, reason: scenario.label);
        expect(api.currentUsername, isNull, reason: scenario.label);
        expect(api.currentUserId, isNull, reason: scenario.label);
        expect(api.currentRoles, isEmpty, reason: scenario.label);

        await requestStarted.future;
        try {
          final resp = await scenario.handler(
            http.Request('POST', Uri.parse('https://localhost:7080/api/v1/auth/logout')),
          );
          logoutGate.complete(resp);
        } catch (err) {
          logoutGate.completeError(err);
        }

        final result = await logoutFuture;
        expect(capturedAuthHeader, 'Bearer active_bearer_token', reason: scenario.label);
        expect(result.remoteRevoked, scenario.expectedRemoteRevoked, reason: scenario.label);
        expect(result.localStorageCleared, isTrue, reason: scenario.label);
        expect(storage.token, isNull, reason: scenario.label);
        expect(storage.username, isNull, reason: scenario.label);
        if (scenario.expectedRemoteRevoked) {
          expect(result.noticeMessage, isNull, reason: scenario.label);
        } else {
          expect(result.noticeMessage, contains('server revocation could not be confirmed'));
        }
      }
    });

    test('secure-storage deletion failure writes hash tombstone and blocks process-restart auto-restore', () async {
      final tempDir = await Directory.systemTemp.createTemp('gt_tombstone_test_');
      addTearDown(() async {
        if (await tempDir.exists()) {
          await tempDir.delete(recursive: true);
        }
      });
      final tombstoneFile = File('${tempDir.path}${Platform.pathSeparator}logout.hash');
      final tombstoneStore = FileLogoutTombstoneStore(tombstoneFile);

      final storage = MemorySessionStorage(
        token: 'stuck_secret_bearer_token',
        username: 'mark.technician',
      )..throwOnClear = true;

      var meCalls = 0;
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/logout') {
          return http.Response('', 204);
        }
        if (request.url.path == '/api/v1/auth/me') {
          meCalls++;
          return http.Response(
            jsonEncode({'id': 'ffffffff-1111-2222-3333-444444444444', 'roles': ['Technician']}),
            200,
          );
        }
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({'accessToken': 'brand_new_token', 'tokenType': 'Bearer'}),
            200,
          );
        }
        return http.Response('', 404);
      });

      final apiBeforeRestart = MobileApiService(
        authToken: 'stuck_secret_bearer_token',
        username: 'mark.technician',
        client: mockClient,
        sessionStorage: storage,
        tombstoneStore: tombstoneStore,
      );

      final logoutResult = await apiBeforeRestart.logout();
      expect(logoutResult.localStorageCleared, isFalse);
      expect(apiBeforeRestart.isAuthenticated, isFalse);
      // Old token remained in failing storage, but durable tombstone holds SHA-256 hash only
      expect(storage.token, 'stuck_secret_bearer_token');
      expect(await tombstoneFile.exists(), isTrue);
      final persistedHash = await tombstoneFile.readAsString();
      expect(persistedHash, sha256Hex('stuck_secret_bearer_token'));
      expect(persistedHash, isNot(contains('stuck_secret_bearer_token')));

      // Simulate full process restart with fresh MobileApiService instance
      final apiAfterRestart = MobileApiService(
        client: mockClient,
        sessionStorage: storage,
        tombstoneStore: tombstoneStore,
      );
      final restoreResult = await apiAfterRestart.restoreVerifiedSession();
      expect(restoreResult.isAuthenticated, isFalse);
      expect(restoreResult.status, SessionRestoreStatus.revoked);
      expect(meCalls, 0);
      expect(apiAfterRestart.isAuthenticated, isFalse);

      // Once storage recovers and user explicitly signs in again, new session persists and clears tombstone
      storage.throwOnClear = false;
      await apiAfterRestart.login('mark.technician', 'Password123!');
      expect(apiAfterRestart.isAuthenticated, isTrue);
      expect(apiAfterRestart.currentUserId, 'ffffffff-1111-2222-3333-444444444444');
      expect(await tombstoneFile.exists(), isFalse);
    });

    test('concurrent logout()+login() and delayed old-session 401/200 never alter newer session', () async {
      final storage = MemorySessionStorage(token: 'old_token', username: 'old.tech');
      final oldLogoutCompleter = Completer<http.Response>();
      final old401Completer = Completer<http.Response>();
      final oldMe200Completer = Completer<http.Response>();

      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/logout' &&
            request.headers['authorization'] == 'Bearer old_token') {
          return oldLogoutCompleter.future;
        }
        if (request.url.path == '/api/v1/assets' &&
            request.headers['authorization'] == 'Bearer old_token') {
          return old401Completer.future;
        }
        if (request.url.path == '/api/v1/auth/me' &&
            request.headers['authorization'] == 'Bearer old_token') {
          return oldMe200Completer.future;
        }
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({'accessToken': 'new_token', 'tokenType': 'Bearer'}),
            200,
          );
        }
        if (request.url.path == '/api/v1/auth/me' &&
            request.headers['authorization'] == 'Bearer new_token') {
          return http.Response(
            jsonEncode({'id': '22222222-2222-3333-4444-555555555555', 'roles': ['Supervisor']}),
            200,
          );
        }
        return http.Response('', 404);
      });

      var unauthorizedFired = false;
      final api = MobileApiService(
        authToken: 'old_token',
        username: 'old.tech',
        userId: '11111111-1111-2222-3333-444444444444',
        roles: const ['Technician'],
        client: mockClient,
        sessionStorage: storage,
        onUnauthorized: () => unauthorizedFired = true,
      );

      // Start delayed old-session requests before logout
      final delayed401Future = api.getFieldTasks();
      final delayedMeFuture = api.getMe();
      await Future<void>.delayed(Duration.zero);

      // Start logout (slow network) then immediately sign in as a new user
      final slowLogoutFuture = api.logout();
      await Future<void>.delayed(Duration.zero);
      await api.login('new.supervisor', 'Password123!');

      // Now complete slow old logout + delayed old 401 + delayed old 200 /me
      oldLogoutCompleter.complete(http.Response('', 503));
      old401Completer.complete(
        http.Response(jsonEncode({'title': 'Unauthorized', 'status': 401}), 401),
      );
      oldMe200Completer.complete(
        http.Response(
          jsonEncode({'id': '11111111-1111-2222-3333-444444444444', 'roles': ['Technician']}),
          200,
        ),
      );

      final logoutRes = await slowLogoutFuture;
      expect(logoutRes.superseded, isTrue);
      await expectLater(delayed401Future, throwsA(isA<ApiException>()));
      await delayedMeFuture;

      // Newer session must remain 100% intact
      expect(unauthorizedFired, isFalse);
      expect(api.isAuthenticated, isTrue);
      expect(api.authToken, 'new_token');
      expect(api.currentUsername, 'new.supervisor');
      expect(api.currentUserId, '22222222-2222-3333-4444-555555555555');
      expect(api.currentRoles, ['Supervisor']);
      expect(storage.token, 'new_token');
    });

    testWidgets('AuthGate transitions immediately to LoginScreen on offline logout and displays truthful notice', (tester) async {
      final storage = MemorySessionStorage(token: 'active_token', username: 'mark.technician');
      final logoutCompleter = Completer<http.Response>();
      final logoutStarted = Completer<void>();

      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/assets') {
          return http.Response(
            jsonEncode({'items': [widgetAssetJson()], 'nextCursor': null}),
            200,
          );
        }
        if (request.url.path == '/api/v1/auth/logout') {
          if (!logoutStarted.isCompleted) {
            logoutStarted.complete();
          }
          return logoutCompleter.future;
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(
        authToken: 'active_token',
        username: 'mark.technician',
        roles: const ['Technician'],
        client: mockClient,
        sessionStorage: storage,
      );

      await tester.pumpWidget(GoldtechFieldApp(apiService: api));
      await tester.pumpAndSettle();
      expect(find.byType(MainFieldNavigation), findsOneWidget);

      // Trigger Sign Out from AppBar and confirm dialog
      await tester.tap(find.byIcon(Icons.logout));
      await tester.pumpAndSettle();
      await tester.tap(find.widgetWithText(ElevatedButton, 'Sign Out'));
      await tester.pump();

      // Immediate transition to LoginScreen BEFORE network finishes
      expect(find.text('Sign in to Goldtech Field'), findsOneWidget);
      expect(find.byType(MainFieldNavigation), findsNothing);
      expect(api.isAuthenticated, isFalse);

      // Remote revocation fails offline -> truthful warning displayed on LoginScreen
      await logoutStarted.future;
      logoutCompleter.completeError(const SocketException('Offline'));
      await tester.pumpAndSettle();

      expect(find.text('Sign in to Goldtech Field'), findsOneWidget);
      expect(
        find.textContaining('server revocation could not be confirmed'),
        findsOneWidget,
      );
      expect(storage.token, isNull);
    });
  });

  group('F-27 — Flutter error sanitization, orphan revocation & HTTP lifecycle', () {
    test('sanitizes HTML, raw non-JSON, oversized detail, bearer tokens, FormatException internals, and preserves safe correlationId', () async {
      final mockClient = MockClient((request) async {
        if (request.url.path.endsWith('11111111-2222-3333-4444-555555555555')) {
          return http.Response(
            '<html><body><h1>502 Bad Gateway</h1><script>alert(1)</script>nginx/1.25</body></html>',
            502,
            headers: {'content-type': 'text/html', 'x-correlation-id': 'corr-html-502'},
          );
        }
        if (request.url.path.endsWith('22222222-2222-3333-4444-555555555555')) {
          return http.Response(
            jsonEncode({
              'title': '<b>Server Failure</b>',
              'status': 500,
              'code': 'internal_error',
              'correlationId': 'corr-json-500',
              'detail':
                  'Leaked Bearer secret_token_xyz987 and active_session_secret_999 ${'X' * 400}',
            }),
            500,
            headers: {'content-type': 'application/problem+json'},
          );
        }
        if (request.url.path.endsWith('33333333-2222-3333-4444-555555555555')) {
          return http.Response('{raw_malformed_secret_body_abc123', 200);
        }
        return http.Response('plain raw error body should not leak', 503);
      });

      final api = MobileApiService(
        authToken: 'active_session_secret_999',
        client: mockClient,
      );

      // 1. Raw HTML 502 error page
      try {
        await api.getAssetById('11111111-2222-3333-4444-555555555555');
        fail('Expected ApiException');
      } on ApiException catch (e) {
        expect(e.statusCode, 502);
        expect(e.correlationId, 'corr-html-502');
        expect(e.detail, isNot(contains('<html')));
        expect(e.detail, isNot(contains('<script')));
        expect(e.detail, isNot(contains('nginx')));
        expect(e.toString(), contains('ref: corr-html-502'));
      }

      // 2. Oversized JSON with HTML and bearer/session token leakage
      try {
        await api.getAssetById('22222222-2222-3333-4444-555555555555');
        fail('Expected ApiException');
      } on ApiException catch (e) {
        expect(e.statusCode, 500);
        expect(e.code, 'internal_error');
        expect(e.correlationId, 'corr-json-500');
        expect(e.title, 'Server Failure');
        expect(e.detail!.length, lessThanOrEqualTo(220));
        expect(e.detail, isNot(contains('secret_token_xyz987')));
        expect(e.detail, isNot(contains('active_session_secret_999')));
        expect(e.detail, contains('Bearer [redacted]'));
      }

      // 3. Malformed JSON must never expose FormatException internals or raw body snippet
      try {
        await api.getAssetById('33333333-2222-3333-4444-555555555555');
        fail('Expected ApiException');
      } on ApiException catch (e) {
        expect(e.code, 'malformed_json');
        expect(e.detail, isNot(contains('FormatException')));
        expect(e.detail, isNot(contains('raw_malformed_secret_body_abc123')));
      }
    });

    test('superseded HTTP 200 login response triggers best-effort revocation of orphan accessToken without touching newer session', () async {
      final slowLoginCompleter = Completer<http.Response>();
      final revokedTokens = <String>[];
      var loginCount = 0;

      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/login') {
          loginCount++;
          if (loginCount == 1) {
            return slowLoginCompleter.future;
          }
          return http.Response(
            jsonEncode({'accessToken': 'newer_valid_token', 'tokenType': 'Bearer'}),
            200,
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({'id': 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee', 'roles': ['Technician']}),
            200,
          );
        }
        if (request.url.path == '/api/v1/auth/logout') {
          final auth = request.headers['authorization'] ?? '';
          revokedTokens.add(auth);
          return http.Response('', 204);
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(client: mockClient);

      final firstLoginFuture = api.login('first.tech', 'Password123!');
      await Future<void>.delayed(Duration.zero);

      // Newer login supersedes first in-flight login
      await api.login('second.tech', 'Password123!');
      expect(api.authToken, 'newer_valid_token');
      expect(api.currentUsername, 'second.tech');

      // First login now returns HTTP 200 with an orphan accessToken
      slowLoginCompleter.complete(
        http.Response(
          jsonEncode({'accessToken': 'orphan_first_token', 'tokenType': 'Bearer'}),
          200,
        ),
      );

      await expectLater(
        firstLoginFuture,
        throwsA(isA<ApiException>().having((e) => e.code, 'code', 'session_superseded')),
      );

      expect(revokedTokens, ['Bearer orphan_first_token']);
      expect(api.isAuthenticated, isTrue);
      expect(api.authToken, 'newer_valid_token');
      expect(api.currentUsername, 'second.tech');
    });

    test('normalizes trailing slashes in baseUrl and close()/dispose() only closes owned http.Client', () async {
      Uri? capturedUri;
      final injectedClient = _TrackingClient();

      final apiWithInjected = MobileApiService(
        baseUrl: 'https://api.goldtech.local///',
        client: injectedClient,
      );
      expect(apiWithInjected.baseUrl, 'https://api.goldtech.local');
      apiWithInjected.close();
      expect(apiWithInjected.isClosed, isTrue);
      expect(injectedClient.closeCalls, 0);

      final mockClient = MockClient((request) async {
        capturedUri = request.url;
        return http.Response(
          jsonEncode({'id': 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee', 'roles': ['Technician']}),
          200,
        );
      });
      final apiNormalized = MobileApiService(
        baseUrl: '  https://api.goldtech.local///  ',
        authToken: 'token',
        client: mockClient,
      );
      await apiNormalized.getMe();
      expect(capturedUri.toString(), 'https://api.goldtech.local/api/v1/auth/me');

      // Owned client closes cleanly on dispose() without throwing
      final apiOwned = MobileApiService(baseUrl: 'https://api.goldtech.local/');
      expect(apiOwned.baseUrl, 'https://api.goldtech.local');
      apiOwned.dispose();
      expect(apiOwned.isClosed, isTrue);
      apiOwned.close(); // idempotent
    });
  });
}
