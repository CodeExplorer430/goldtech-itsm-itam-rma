import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

void main() {
  group('Auth & Secure Session Storage Lifecycle', () {
    test('login() persists token & username, restoreSession() recovers them, logout() deletes them', () async {
      final storage = MemorySessionStorage();
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/login') {
          final body = jsonDecode(request.body) as Map<String, dynamic>;
          expect(body['useCookies'], false);
          return http.Response(
            jsonEncode({
              'accessToken': 'opaque_test_bearer_token',
              'tokenType': 'Bearer',
              'expiresAt': '2026-11-03T04:00:00Z',
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          expect(request.headers['authorization'], 'Bearer opaque_test_bearer_token');
          return http.Response(
            jsonEncode({
              'id': 'ffffffff-1111-2222-3333-444444444444',
              'roles': ['Technician'],
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/logout') {
          return http.Response('', 204);
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      await api.login('mark.technician', 'Password123!');

      expect(api.isAuthenticated, isTrue);
      expect(api.currentRoles, ['Technician']);
      expect(storage.token, 'opaque_test_bearer_token');
      expect(storage.username, 'mark.technician');

      final restoredApi = MobileApiService(client: mockClient, sessionStorage: storage);
      expect(await restoredApi.restoreSession(), isTrue);
      expect(restoredApi.isAuthenticated, isTrue);
      expect(restoredApi.authToken, 'opaque_test_bearer_token');
      expect(restoredApi.currentUsername, 'mark.technician');
      expect(restoredApi.currentRoles, ['Technician']);

      await restoredApi.logout();
      expect(restoredApi.isAuthenticated, isFalse);
      expect(restoredApi.currentRoles, isEmpty);
      expect(storage.token, isNull);
      expect(storage.username, isNull);
    });

    test('restoreSession() fails closed when storage throws', () async {
      final storage = MemorySessionStorage()..throwOnRead = true;
      final api = MobileApiService(sessionStorage: storage);

      expect(await api.restoreSession(), isFalse);
      expect(api.isAuthenticated, isFalse);
    });

    test('restoreVerifiedSession() fails closed on revoked 401 and clears cached session', () async {
      final storage = MemorySessionStorage()
        ..token = 'revoked_cached_token'
        ..username = 'mark.technician';
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/auth/me');
        return http.Response(
          jsonEncode({
            'title': 'Unauthorized',
            'status': 401,
            'detail': 'Token revoked.',
            'code': 'session_revoked',
          }),
          401,
          headers: {'content-type': 'application/problem+json'},
        );
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      final result = await api.restoreVerifiedSession();

      expect(result.isAuthenticated, isFalse);
      expect(result.status, SessionRestoreStatus.revoked);
      expect(api.isAuthenticated, isFalse);
      expect(api.authToken, isNull);
      expect(api.currentUsername, isNull);
      expect(api.currentRoles, isEmpty);
      expect(storage.token, isNull);
      expect(storage.username, isNull);
      expect(storage.clearCalls, 1);
    });

    test('restoreVerifiedSession() revokes best-effort and clears session on changed role (Requester)', () async {
      final storage = MemorySessionStorage()
        ..token = 'downgraded_token'
        ..username = 'mark.technician';
      var logoutCalled = false;
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({
              'id': 'ffffffff-1111-2222-3333-444444444444',
              'roles': ['Requester'],
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/logout') {
          logoutCalled = true;
          expect(request.headers['authorization'], 'Bearer downgraded_token');
          return http.Response('', 204);
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      final result = await api.restoreVerifiedSession();

      expect(result.isAuthenticated, isFalse);
      expect(result.status, SessionRestoreStatus.unauthorizedRole);
      expect(logoutCalled, isTrue);
      expect(api.isAuthenticated, isFalse);
      expect(api.authToken, isNull);
      expect(api.currentUsername, isNull);
      expect(api.currentRoles, isEmpty);
      expect(storage.token, isNull);
      expect(storage.username, isNull);
      expect(storage.clearCalls, 1);
    });

    test('restoreVerifiedSession() accepts Supervisor role and rejects empty or absent roles', () async {
      final supervisorStorage = MemorySessionStorage()
        ..token = 'supervisor_token'
        ..username = 'lead.supervisor';
      final supervisorClient = MockClient((request) async {
        return http.Response(
          jsonEncode({
            'id': 'aaaaaaaa-1111-2222-3333-444444444444',
            'roles': ['Supervisor'],
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });
      final supervisorApi = MobileApiService(
        client: supervisorClient,
        sessionStorage: supervisorStorage,
      );
      expect((await supervisorApi.restoreVerifiedSession()).isAuthenticated, isTrue);
      expect(supervisorApi.currentRoles, ['Supervisor']);

      for (final body in [
        jsonEncode({'id': 'aaaaaaaa-1111-2222-3333-444444444444', 'roles': []}),
        jsonEncode({'id': 'aaaaaaaa-1111-2222-3333-444444444444'}),
      ]) {
        final storage = MemorySessionStorage()
          ..token = 'no_role_token'
          ..username = 'stale.user';
        final mockClient = MockClient((request) async {
          if (request.url.path == '/api/v1/auth/me') {
            return http.Response(body, 200, headers: {'content-type': 'application/json'});
          }
          if (request.url.path == '/api/v1/auth/logout') {
            return http.Response('', 204);
          }
          return http.Response('', 404);
        });

        final api = MobileApiService(client: mockClient, sessionStorage: storage);
        expect(await api.restoreSession(), isFalse);
        expect(api.isAuthenticated, isFalse);
        expect(api.authToken, isNull);
        expect(api.currentUsername, isNull);
        expect(storage.token, isNull);
        expect(storage.username, isNull);
      }
    });

    test('restoreVerifiedSession() rejects malformed /me payloads and clears storage', () async {
      final malformedPayloads = [
        '{not-valid-json',
        jsonEncode('string-instead-of-object'),
        jsonEncode(['Technician']),
        jsonEncode({'id': '', 'roles': ['Technician']}),
        jsonEncode({'roles': ['Technician']}),
        jsonEncode({'id': 'user-1', 'roles': 'Technician'}),
        jsonEncode({'id': 'user-1', 'roles': [123, null]}),
        jsonEncode({'id': 'user-1', 'roles': ['   ']}),
      ];

      for (final payload in malformedPayloads) {
        final storage = MemorySessionStorage()
          ..token = 'cached_token'
          ..username = 'mark.technician';
        final mockClient = MockClient((request) async {
          return http.Response(payload, 200, headers: {'content-type': 'application/json'});
        });

        final api = MobileApiService(client: mockClient, sessionStorage: storage);
        final result = await api.restoreVerifiedSession();

        expect(result.isAuthenticated, isFalse);
        expect(result.status, SessionRestoreStatus.invalidResponse);
        expect(api.isAuthenticated, isFalse);
        expect(api.authToken, isNull);
        expect(api.currentUsername, isNull);
        expect(storage.token, isNull);
        expect(storage.username, isNull);
      }
    });

    test('restoreVerifiedSession() fails closed on 503, 403, SocketException, and TimeoutException', () async {
      final failures = <({Future<http.Response> Function(http.Request) handler, SessionRestoreStatus expected})>[
        (
          handler: (_) async => http.Response('Service Unavailable', 503),
          expected: SessionRestoreStatus.serverUnavailable,
        ),
        (
          handler: (_) async => http.Response('Forbidden', 403),
          expected: SessionRestoreStatus.unauthorizedRole,
        ),
        (
          handler: (_) async => throw const SocketException('Network unreachable'),
          expected: SessionRestoreStatus.serverUnavailable,
        ),
        (
          handler: (_) async => throw TimeoutException('Timed out'),
          expected: SessionRestoreStatus.serverUnavailable,
        ),
      ];

      for (final scenario in failures) {
        final storage = MemorySessionStorage()
          ..token = 'offline_cached_token'
          ..username = 'mark.technician';
        final mockClient = MockClient(scenario.handler);

        final api = MobileApiService(client: mockClient, sessionStorage: storage);
        final result = await api.restoreVerifiedSession();

        expect(result.isAuthenticated, isFalse);
        expect(result.status, scenario.expected);
        expect(api.isAuthenticated, isFalse);
        expect(api.authToken, isNull);
        expect(api.currentUsername, isNull);
        expect(storage.token, isNull);
        expect(storage.username, isNull);
        expect(storage.clearCalls, 1);
      }
    });
  });
}
