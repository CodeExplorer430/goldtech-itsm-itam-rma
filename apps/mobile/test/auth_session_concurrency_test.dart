import 'dart:async';
import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

void main() {
  group('Auth & Secure Session Storage Lifecycle', () {
    test('login() verifies /me role BEFORE writing secure storage and rejects Requester', () async {
      final storage = MemorySessionStorage();
      var logoutCalled = false;
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({
              'accessToken': 'requester_token',
              'tokenType': 'Bearer',
              'expiresAt': '2026-11-03T04:00:00Z',
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({
              'id': 'bbbbbbbb-1111-2222-3333-444444444444',
              'roles': ['Requester'],
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/logout') {
          logoutCalled = true;
          return http.Response('', 204);
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      await expectLater(
        () => api.login('alice.requester', 'Password123!'),
        throwsA(
          isA<ApiException>()
              .having((e) => e.statusCode, 'statusCode', 403)
              .having((e) => e.code, 'code', 'forbidden_role'),
        ),
      );

      expect(logoutCalled, isTrue);
      expect(storage.writeCalls, 0);
      expect(storage.token, isNull);
      expect(api.isAuthenticated, isFalse);
      expect(api.authToken, isNull);
    });

    test('concurrent logout() racing an in-flight restore prevents resurrection', () async {
      final storage = MemorySessionStorage()
        ..token = 'cached_token'
        ..username = 'mark.technician';
      final meCompleter = Completer<http.Response>();

      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/me') {
          return meCompleter.future;
        }
        return http.Response('', 204);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      final restoreFuture = api.restoreVerifiedSession();
      await Future<void>.delayed(Duration.zero);

      await api.logout();
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);

      meCompleter.complete(
        http.Response(
          jsonEncode({
            'id': 'ffffffff-1111-2222-3333-444444444444',
            'roles': ['Technician'],
          }),
          200,
          headers: {'content-type': 'application/json'},
        ),
      );

      final result = await restoreFuture;
      expect(result.status, SessionRestoreStatus.superseded);
      expect(result.isAuthenticated, isFalse);
      expect(api.isAuthenticated, isFalse);
      expect(api.authToken, isNull);
      expect(storage.token, isNull);
    });

    test('concurrent login() replacing an in-flight restore is not wiped by stale restore', () async {
      final storage = MemorySessionStorage()
        ..token = 'stale_token'
        ..username = 'stale.technician';
      final staleMeCompleter = Completer<http.Response>();

      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({
              'accessToken': 'fresh_token',
              'tokenType': 'Bearer',
              'expiresAt': '2026-11-03T04:00:00Z',
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          final auth = request.headers['authorization'];
          if (auth == 'Bearer stale_token') {
            return staleMeCompleter.future;
          }
          return http.Response(
            jsonEncode({
              'id': 'cccccccc-1111-2222-3333-444444444444',
              'roles': ['Supervisor'],
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      final restoreFuture = api.restoreVerifiedSession();
      await Future<void>.delayed(Duration.zero);

      await api.login('new.supervisor', 'Password123!');
      expect(api.isAuthenticated, isTrue);
      expect(api.authToken, 'fresh_token');
      expect(api.currentUsername, 'new.supervisor');

      staleMeCompleter.complete(
        http.Response(
          jsonEncode({'title': 'Unauthorized', 'status': 401, 'code': 'session_revoked'}),
          401,
          headers: {'content-type': 'application/problem+json'},
        ),
      );

      final result = await restoreFuture;
      expect(result.status, SessionRestoreStatus.superseded);
      expect(api.isAuthenticated, isTrue);
      expect(api.authToken, 'fresh_token');
      expect(api.currentUsername, 'new.supervisor');
      expect(api.currentRoles, ['Supervisor']);
      expect(storage.token, 'fresh_token');
    });

    test('logout() fails closed and clears local session on network failure', () async {
      final storage = MemorySessionStorage()
        ..token = 'opaque_test_bearer_token'
        ..username = 'mark.technician';
      final mockClient = MockClient((request) async {
        throw http.ClientException('Connection reset by peer');
      });

      final api = MobileApiService(
        authToken: 'opaque_test_bearer_token',
        username: 'mark.technician',
        userId: 'ffffffff-1111-2222-3333-444444444444',
        client: mockClient,
        sessionStorage: storage,
      );

      final result = await api.logout();
      expect(result.remoteRevoked, isFalse);
      expect(result.localStorageCleared, isTrue);
      expect(result.noticeMessage, isNotNull);
      expect(api.isAuthenticated, isFalse);
      expect(api.authToken, isNull);
      expect(api.currentUsername, isNull);
      expect(api.currentUserId, isNull);
      expect(api.currentRoles, isEmpty);
      expect(storage.token, isNull);
      expect(storage.username, isNull);
    });

    test('MobileApiService rejects cleartext http:// baseUrl and triggers onUnauthorized on 401', () async {
      expect(
        () => MobileApiService(baseUrl: 'http://localhost:7080'),
        throwsArgumentError,
      );

      var unauthorizedFired = false;
      final mockClient = MockClient((request) async {
        return http.Response(
          jsonEncode({'title': 'Unauthorized', 'status': 401, 'code': 'unauthenticated'}),
          401,
          headers: {'content-type': 'application/problem+json'},
        );
      });

      final api = MobileApiService(
        authToken: 'token',
        client: mockClient,
        onUnauthorized: () => unauthorizedFired = true,
      );

      await expectLater(api.getFieldTasks, throwsA(isA<ApiException>()));
      expect(unauthorizedFired, isTrue);
      expect(api.isAuthenticated, isFalse);
    });
  });
}
