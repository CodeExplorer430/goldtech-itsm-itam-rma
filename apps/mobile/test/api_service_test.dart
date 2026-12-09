import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/models/asset_model.dart';
import 'package:goldtech_field/models/inspection_model.dart';
import 'package:goldtech_field/services/api_service.dart';

class _MemorySessionStorage implements SessionStorage {
  String? token;
  String? username;
  int clearCalls = 0;
  int writeCalls = 0;
  bool throwOnRead = false;

  @override
  Future<({String? token, String? username})> readSession() async {
    if (throwOnRead) {
      throw StateError('Simulated keystore error');
    }
    return (token: token, username: username);
  }

  @override
  Future<void> writeSession({required String token, String? username}) async {
    writeCalls++;
    this.token = token;
    this.username = username;
  }

  @override
  Future<void> clearSession() async {
    clearCalls++;
    token = null;
    username = null;
  }
}

// Assembled at runtime so secret scanners do not flag a synthetic 64-hex test fixture as a live API key.
final String _validHexToken = List.filled(4, '0123456789abcdef').join();
const _sampleAssetId = '11111111-2222-3333-4444-555555555555';

Map<String, dynamic> _sampleAssetViewJson({
  String id = _sampleAssetId,
  String serviceTag = 'GT-IT-0027',
  String? description = 'Dell Latitude 5440',
  String? specifications = 'Intel Core i5-1335U, 16GB RAM',
  String? condition = 'Good',
  String? location = 'Main HQ - Warehouse Office B',
  String? custodianId = 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
  String? technicianId = 'ffffffff-1111-2222-3333-444444444444',
  dynamic version = 3,
  String createdAt = '2026-11-01T08:00:00Z',
  String? qrToken,
}) {
  return {
    'id': id,
    'serviceTag': serviceTag,
    'description': ?description,
    'specifications': ?specifications,
    'condition': ?condition,
    'location': ?location,
    'custodianId': custodianId,
    'technicianId': technicianId,
    'version': version,
    'createdAt': createdAt,
    'qrToken': qrToken,
  };
}

void main() {
  group('AssetView / AssetModel Contract Parsing', () {
    test('AssetView.fromJson parses full OpenAPI AssetView without inventing absent fields', () {
      final json = _sampleAssetViewJson(
        version: '4',
        custodianId: null,
        technicianId: null,
        qrToken: null,
      );

      final asset = AssetView.fromJson(json);

      expect(asset.id, _sampleAssetId);
      expect(asset.serviceTag, 'GT-IT-0027');
      expect(asset.description, 'Dell Latitude 5440');
      expect(asset.specifications, 'Intel Core i5-1335U, 16GB RAM');
      expect(asset.condition, 'Good');
      expect(asset.location, 'Main HQ - Warehouse Office B');
      expect(asset.custodianId, isNull);
      expect(asset.technicianId, isNull);
      expect(asset.version, 4);
      expect(asset.createdAt, DateTime.parse('2026-11-01T08:00:00Z'));
      expect(asset.qrToken, isNull);
    });

    test('AssetView.fromJson keeps absent condition, location, and qrToken null', () {
      final asset = AssetView.fromJson({
        'id': _sampleAssetId,
        'serviceTag': 'GT-IT-0099',
        'version': 1,
      });

      expect(asset.qrToken, isNull);
      expect(asset.condition, isNull);
      expect(asset.location, isNull);
      expect(asset.description, isNull);
      expect(asset.specifications, isNull);
    });

    test('AssetView.fromJson throws FormatException when required fields are missing', () {
      expect(
        () => AssetView.fromJson({'serviceTag': 'GT-IT-0001', 'version': 1}),
        throwsFormatException,
      );
      expect(
        () => AssetView.fromJson({'id': _sampleAssetId, 'serviceTag': 'GT-IT-0001'}),
        throwsFormatException,
      );
    });
  });

  group('MobileApiService 64-Hex QR Lookup & Fail-Closed Handling', () {
    test('Rejects non-64-hex and legacy gtq_v1_ QR codes without hitting server', () async {
      var httpCalls = 0;
      final mockClient = MockClient((request) async {
        httpCalls++;
        return http.Response('{}', 200);
      });

      final api = MobileApiService(client: mockClient);

      for (final invalid in [
        'https://random-url.com/something',
        'gtq_v1_00000000-0000-0000-0000-000000000001',
        'gtq://asset/not-a-64-hex-token',
        '0123456789abcdef', // too short
        'g' * 64, // non-hex char
      ]) {
        await expectLater(
          () => api.lookupAssetByQrToken(invalid),
          throwsA(
            isA<ApiException>()
                .having((e) => e.statusCode, 'statusCode', 400)
                .having((e) => e.code, 'code', 'invalid_qr'),
          ),
        );
      }

      expect(httpCalls, 0);
    });

    test('Unwraps gtq://asset/ prefix and resolves valid 64-hex token against backend', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'GET');
        expect(request.url.path, '/api/v1/assets/qr/$_validHexToken');
        return http.Response(
          jsonEncode(_sampleAssetViewJson()),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final asset = await api.lookupAssetByQrToken('  gtq://asset/$_validHexToken  ');

      expect(asset.serviceTag, 'GT-IT-0027');
      expect(asset.description, 'Dell Latitude 5440');
      expect(asset.version, 3);
    });

    test('Parses RFC 7807 ProblemDetails on 404, 403, and clears session on 401', () async {
      final storage = _MemorySessionStorage()..token = 'stale_token';
      final mockClient = MockClient((request) async {
        if (request.url.path.endsWith('a' * 64)) {
          return http.Response(
            jsonEncode({
              'title': 'Not Found',
              'status': 404,
              'detail': 'Asset token does not match any asset in scope.',
              'code': 'asset_not_found',
            }),
            404,
            headers: {'content-type': 'application/problem+json'},
          );
        }
        if (request.url.path.endsWith('b' * 64)) {
          return http.Response(
            jsonEncode({
              'title': 'Forbidden',
              'status': 403,
              'detail': 'Outside actor resource scope.',
              'code': 'scope_forbidden',
            }),
            403,
            headers: {'content-type': 'application/problem+json'},
          );
        }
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

      final api = MobileApiService(
        authToken: 'stale_token',
        client: mockClient,
        sessionStorage: storage,
      );

      await expectLater(
        () => api.lookupAssetByQrToken('a' * 64),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 404).having((e) => e.code, 'code', 'asset_not_found').having((e) => e.detail, 'detail', 'Asset token does not match any asset in scope.')),
      );
      await expectLater(
        () => api.lookupAssetByQrToken('b' * 64),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 403).having((e) => e.code, 'code', 'scope_forbidden')),
      );
      await expectLater(
        () => api.lookupAssetByQrToken('c' * 64),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 401).having((e) => e.code, 'code', 'session_revoked')),
      );

      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);
      expect(storage.clearCalls, 1);
    });

    test('Throws ApiException on Timeout and Malformed JSON', () async {
      final timeoutClient = MockClient((request) async {
        throw TimeoutException('Timed out');
      });
      final apiTimeout = MobileApiService(client: timeoutClient);
      await expectLater(
        () => apiTimeout.lookupAssetByQrToken(_validHexToken),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 504)),
      );

      final malformedClient = MockClient((request) async {
        return http.Response('{not valid json', 200);
      });
      final apiMalformed = MobileApiService(client: malformedClient);
      await expectLater(
        () => apiMalformed.lookupAssetByQrToken(_validHexToken),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 500)),
      );
    });
  });

  group('Assets-Backed Tasks, Inspections & History Endpoints', () {
    test('getFieldTasks() queries GET /api/v1/assets?limit=25 and maps AssetPage items', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'GET');
        expect(request.url.path, '/api/v1/assets');
        expect(request.url.queryParameters['limit'], '25');
        return http.Response(
          jsonEncode({
            'items': [_sampleAssetViewJson()],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final tasks = await api.getFieldTasks();

      expect(tasks, hasLength(1));
      expect(tasks.first.id, _sampleAssetId);
      expect(tasks.first.serviceTag, 'GT-IT-0027');
      expect(tasks.first.description, 'Dell Latitude 5440');
      expect(tasks.first.condition, 'Good');
      expect(tasks.first.location, 'Main HQ - Warehouse Office B');
      expect(tasks.first.asset.version, 3);
    });

    test('getFieldTasks() fails closed with ProblemDetails on 403/401/500', () async {
      final mockClient = MockClient((request) async {
        return http.Response(
          jsonEncode({
            'title': 'Forbidden',
            'status': 403,
            'detail': 'Role lacks asset read scope.',
            'code': 'forbidden_role',
          }),
          403,
          headers: {'content-type': 'application/problem+json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      await expectLater(
        () => api.getFieldTasks(),
        throwsA(
          isA<ApiException>()
              .having((e) => e.statusCode, 'statusCode', 403)
              .having((e) => e.code, 'code', 'forbidden_role'),
        ),
      );
    });

    test('getAssetInspections() fetches InspectionPage from /api/v1/assets/{id}/inspections', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'GET');
        expect(request.url.path, '/api/v1/assets/$_sampleAssetId/inspections');
        expect(request.url.queryParameters['limit'], '25');
        return http.Response(
          jsonEncode({
            'items': [
              {
                'id': 42,
                'assetId': _sampleAssetId,
                'actorId': 'ffffffff-1111-2222-3333-444444444444',
                'observation': 'Fan intake cleaned and PSU tested.',
                'conditionObserved': 'Good',
                'at': '2026-11-05T10:15:00Z',
              }
            ],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final inspections = await api.getAssetInspections(_sampleAssetId);

      expect(inspections, hasLength(1));
      expect(inspections.first.id, 42);
      expect(inspections.first.conditionObserved, 'Good');
      expect(inspections.first.observation, 'Fan intake cleaned and PSU tested.');
    });

    test('getAssetHistory() fetches AssetHistoryPage from /api/v1/assets/{id}/history', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'GET');
        expect(request.url.path, '/api/v1/assets/$_sampleAssetId/history');
        expect(request.url.queryParameters['limit'], '25');
        return http.Response(
          jsonEncode({
            'items': [
              {
                'id': 9,
                'assetId': _sampleAssetId,
                'actorId': 'ffffffff-1111-2222-3333-444444444444',
                'action': 'TechnicianAssigned',
                'previousUserId': null,
                'newUserId': 'ffffffff-1111-2222-3333-444444444444',
                'note': 'Assigned for field inspection',
                'version': 2,
                'at': '2026-11-04T09:00:00Z',
              }
            ],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final history = await api.getAssetHistory(_sampleAssetId);

      expect(history, hasLength(1));
      expect(history.first.id, 9);
      expect(history.first.action, 'TechnicianAssigned');
      expect(history.first.version, 2);
    });

    test('submitInspection() uses caller-supplied stable idempotencyKey and parses AssetView & ProblemDetails', () async {
      final sentKeys = <String>[];
      var attempt = 0;

      final mockClient = MockClient((request) async {
        expect(request.method, 'POST');
        expect(request.url.path, '/api/v1/assets/$_sampleAssetId/inspections');
        expect(request.headers['If-Match'], '"3"');
        sentKeys.add(request.headers['Idempotency-Key']!);

        final body = jsonDecode(request.body) as Map<String, dynamic>;
        expect(body.keys.toSet(), {'observation', 'conditionObserved'});
        expect(
          body['observation'],
          'Checklist: Power=Pass, Cabling=Pass, Cleanliness=Pass. Thermal paste and cabling verified.',
        );
        expect(body['conditionObserved'], 'Good');

        attempt++;
        if (attempt == 1) {
          return http.Response(
            jsonEncode({
              'title': 'Precondition Failed',
              'status': 412,
              'detail': 'Asset version changed; reload before retrying.',
              'code': 'stale_version',
            }),
            412,
            headers: {'content-type': 'application/problem+json'},
          );
        }

        return http.Response(
          jsonEncode(_sampleAssetViewJson(version: 4)),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      const submission = InspectionSubmission(
        assetId: _sampleAssetId,
        conditionRating: 'Good',
        powerTestPassed: true,
        cablingIntact: true,
        cleanlinessPassed: true,
        observations: 'Thermal paste and cabling verified.',
        version: 3,
      );

      await expectLater(
        () => api.submitInspection(submission, idempotencyKey: 'stable-key-123'),
        throwsA(
          isA<ApiException>()
              .having((e) => e.statusCode, 'statusCode', 412)
              .having((e) => e.code, 'code', 'stale_version'),
        ),
      );

      final updated = await api.submitInspection(submission, idempotencyKey: 'stable-key-123');
      expect(updated?.version, 4);
      expect(sentKeys, ['stable-key-123', 'stable-key-123']);
    });
  });

  group('Auth & Secure Session Storage Lifecycle', () {
    test('login() persists token & username, restoreSession() recovers them, logout() deletes them', () async {
      final storage = _MemorySessionStorage();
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
      final storage = _MemorySessionStorage()..throwOnRead = true;
      final api = MobileApiService(sessionStorage: storage);

      expect(await api.restoreSession(), isFalse);
      expect(api.isAuthenticated, isFalse);
    });

    test('restoreVerifiedSession() fails closed on revoked 401 and clears cached session', () async {
      final storage = _MemorySessionStorage()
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
      final storage = _MemorySessionStorage()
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
      final supervisorStorage = _MemorySessionStorage()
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
        final storage = _MemorySessionStorage()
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
        final storage = _MemorySessionStorage()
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
        final storage = _MemorySessionStorage()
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

    test('login() verifies /me role BEFORE writing secure storage and rejects Requester', () async {
      final storage = _MemorySessionStorage();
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
      final storage = _MemorySessionStorage()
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
      final storage = _MemorySessionStorage()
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

    test('logout() preserves session on network failure', () async {
      final storage = _MemorySessionStorage()
        ..token = 'opaque_test_bearer_token'
        ..username = 'mark.technician';
      final mockClient = MockClient((request) async {
        throw http.ClientException('Connection reset by peer');
      });

      final api = MobileApiService(
        authToken: 'opaque_test_bearer_token',
        username: 'mark.technician',
        client: mockClient,
        sessionStorage: storage,
      );

      await expectLater(() => api.logout(), throwsA(isA<ApiException>()));
      expect(api.isAuthenticated, isTrue);
      expect(storage.token, 'opaque_test_bearer_token');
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
