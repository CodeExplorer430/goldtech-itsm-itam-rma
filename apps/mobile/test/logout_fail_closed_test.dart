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

    test('logout() clears secure storage or writes tombstone BEFORE network revocation completes', () async {
      // Case 1: normal storage is already wiped while HTTP logout is still suspended
      final normalStorage = MemorySessionStorage(
        token: 'mid_flight_token',
        username: 'mark.technician',
      );
      final hangingLogout = Completer<http.Response>();
      final httpStarted = Completer<void>();

      final api = MobileApiService(
        authToken: 'mid_flight_token',
        username: 'mark.technician',
        client: MockClient((request) async {
          if (!httpStarted.isCompleted) httpStarted.complete();
          return hangingLogout.future;
        }),
        sessionStorage: normalStorage,
      );

      final logoutFuture = api.logout();
      await httpStarted.future;

      // Process could be killed right here while HTTP request is still in flight
      expect(api.isAuthenticated, isFalse);
      expect(api.authToken, isNull);
      expect(normalStorage.token, isNull);
      expect(normalStorage.clearCalls, 1);

      hangingLogout.complete(http.Response('', 204));
      await logoutFuture;

      // Case 2: failing storage deletion writes durable hash tombstone BEFORE HTTP completes
      final failingStorage = MemorySessionStorage(
        token: 'stuck_mid_flight_token',
        username: 'mark.technician',
      )..throwOnClear = true;
      final tombstoneStore = MemoryLogoutTombstoneStore();
      final hangingLogout2 = Completer<http.Response>();
      final httpStarted2 = Completer<void>();

      final api2 = MobileApiService(
        authToken: 'stuck_mid_flight_token',
        username: 'mark.technician',
        client: MockClient((request) async {
          if (!httpStarted2.isCompleted) httpStarted2.complete();
          return hangingLogout2.future;
        }),
        sessionStorage: failingStorage,
        tombstoneStore: tombstoneStore,
      );

      final logoutFuture2 = api2.logout();
      await httpStarted2.future;

      expect(tombstoneStore.hash, sha256Hex('stuck_mid_flight_token'));

      hangingLogout2.complete(http.Response('', 204));
      final res2 = await logoutFuture2;
      expect(res2.localStorageCleared, isFalse);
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
      expect(storage.token, 'stuck_secret_bearer_token');
      expect(await tombstoneFile.exists(), isTrue);
      final persistedHash = await tombstoneFile.readAsString();
      expect(persistedHash, sha256Hex('stuck_secret_bearer_token'));
      expect(persistedHash, isNot(contains('stuck_secret_bearer_token')));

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

      final delayed401Future = api.getFieldTasks();
      final delayedMeFuture = api.getMe();
      await Future<void>.delayed(Duration.zero);

      final slowLogoutFuture = api.logout();
      await Future<void>.delayed(Duration.zero);
      await api.login('new.supervisor', 'Password123!');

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

      await tester.tap(find.byIcon(Icons.logout));
      await tester.pumpAndSettle();
      await tester.tap(find.widgetWithText(ElevatedButton, 'Sign Out'));
      await tester.pump();

      expect(find.text('Sign in to Goldtech Field'), findsOneWidget);
      expect(find.byType(MainFieldNavigation), findsNothing);
      expect(api.isAuthenticated, isFalse);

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
}
