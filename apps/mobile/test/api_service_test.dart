import 'dart:async';
import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/models/inspection_model.dart';
import 'package:goldtech_field/services/api_service.dart';

void main() {
  group('MobileApiService & QR Validation Tests (Fail-Closed)', () {
    test('Rejects QR codes that lack gtq_v1_ prefix', () async {
      final api = MobileApiService();
      expect(
        () => api.lookupAssetByQrToken('https://random-url.com/something'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 400)),
      );
    });

    test('Resolves valid asset token when server returns 200 OK', () async {
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/assets/qr/gtq_v1_00000000-0000-0000-0000-000000000001');
        return http.Response(
          jsonEncode({
            'id': 'ast_001',
            'serviceTag': 'GT-AST-2026-0001',
            'opaqueToken': 'gtq_v1_00000000-0000-0000-0000-000000000001',
            'assetType': 'Laptop',
            'makeModel': 'Dell Latitude 5440',
            'serialNumber': 'DL-882910-PH',
            'department': 'Logistics',
            'location': 'Main HQ - Warehouse Office B',
            'status': 'InService',
            'specifications': {'CPU': 'Intel Core i5-1335U'},
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(client: mockClient);
      final asset = await api.lookupAssetByQrToken('gtq://asset/gtq_v1_00000000-0000-0000-0000-000000000001');

      expect(asset.serviceTag, 'GT-AST-2026-0001');
      expect(asset.makeModel, 'Dell Latitude 5440');
      expect(asset.department, 'Logistics');
    });

    test('Throws ApiException on 404 without returning fabricated fallback', () async {
      final mockClient = MockClient((request) async {
        return http.Response('{"title":"Not Found"}', 404, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.lookupAssetByQrToken('gtq_v1_unknown_token'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 404)),
      );
    });

    test('Throws ApiException on 401 Session Expired', () async {
      final mockClient = MockClient((request) async {
        return http.Response('{"title":"Unauthorized"}', 401, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.lookupAssetByQrToken('gtq_v1_any_token'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 401)),
      );
    });

    test('Throws ApiException on 403 Forbidden Access', () async {
      final mockClient = MockClient((request) async {
        return http.Response('{"title":"Forbidden"}', 403, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.lookupAssetByQrToken('gtq_v1_restricted_asset'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 403)),
      );
    });

    test('Throws ApiException on Network Timeout', () async {
      final mockClient = MockClient((request) async {
        throw TimeoutException('Connection timed out');
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.lookupAssetByQrToken('gtq_v1_timeout_test'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 504)),
      );
    });

    test('Throws ApiException on Malformed JSON response', () async {
      final mockClient = MockClient((request) async {
        return http.Response('{not valid json', 200, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.lookupAssetByQrToken('gtq_v1_malformed_test'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 500)),
      );
    });

    test('Throws ApiException on inspection submission failure without reporting success', () async {
      final mockClient = MockClient((request) async {
        return http.Response('{"title":"Validation Error"}', 400, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      const submission = InspectionSubmission(
        assetId: 'ast_001',
        conditionRating: 'Good',
        powerTestPassed: true,
        cablingIntact: true,
        cleanlinessPassed: true,
        observations: 'Routine inspection passed.',
      );

      expect(
        () => api.submitInspection(submission),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 400)),
      );
    });

    test('Submits inspection successfully when server returns 201 Created', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'POST');
        expect(request.url.path, '/api/v1/assets/ast_001/inspections');
        return http.Response('{"id":"insp_123","status":"Recorded"}', 201, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      const submission = InspectionSubmission(
        assetId: 'ast_001',
        conditionRating: 'Excellent',
        powerTestPassed: true,
        cablingIntact: true,
        cleanlinessPassed: true,
        observations: 'Brand new unit verified.',
      );

      // Should complete without exception
      await api.submitInspection(submission);
    });

    test('Throws ApiException on task list failure without returning synthetic tasks', () async {
      final mockClient = MockClient((request) async {
        return http.Response('Internal Server Error', 500);
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.getFieldTasks(),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 500)),
      );
    });

    test('Resolves task list successfully when server returns 200 OK', () async {
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/technician/field-tasks');
        return http.Response(
          jsonEncode([
            {
              'id': 'task_001',
              'taskNumber': 'TSK-2026-0001',
              'title': 'Routine Hardware Audit',
              'location': 'Warehouse B',
              'priority': 'Medium',
              'status': 'Pending',
              'scheduledDate': '2026-11-05T08:00:00Z',
            }
          ]),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(client: mockClient);
      final tasks = await api.getFieldTasks();
      expect(tasks.length, 1);
      expect(tasks.first.id, 'task_001');
      expect(tasks.first.title, 'Routine Hardware Audit');
    });

    test('Authenticates native session with useCookies=false and caches Bearer token', () async {
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/auth/login');
        final body = jsonDecode(request.body) as Map<String, dynamic>;
        expect(body['username'], 'mark.technician');
        expect(body['password'], 'Password123!');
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
      });

      final api = MobileApiService(client: mockClient);
      final res = await api.login('mark.technician', 'Password123!');

      expect(res['accessToken'], 'opaque_test_bearer_token');
      expect(api.isAuthenticated, true);
      expect(api.authToken, 'opaque_test_bearer_token');
      expect(api.currentUsername, 'mark.technician');
    });

    test('Throws ApiException on invalid credentials (401)', () async {
      final mockClient = MockClient((request) async {
        return http.Response('{"title":"Unauthorized"}', 401, headers: {'content-type': 'application/json'});
      });

      final api = MobileApiService(client: mockClient);
      expect(
        () => api.login('wrong.user', 'badpass'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 401)),
      );
      expect(api.isAuthenticated, false);
    });

    test('Retrieves technician identity via getMe()', () async {
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/auth/me');
        expect(request.headers['authorization'], 'Bearer opaque_test_bearer_token');

        return http.Response(
          jsonEncode({
            'id': 'e8e5ef0a-3a27-4a0b-9993-e40ffc2b3e8e',
            'roles': ['Technician'],
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(
        authToken: 'opaque_test_bearer_token',
        client: mockClient,
      );

      final me = await api.getMe();
      expect(me['id'], 'e8e5ef0a-3a27-4a0b-9993-e40ffc2b3e8e');
      expect((me['roles'] as List<dynamic>).contains('Technician'), true);
    });

    test('Revokes session and clears stored token on logout()', () async {
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/auth/logout');
        return http.Response('', 204);
      });

      final api = MobileApiService(
        authToken: 'opaque_test_bearer_token',
        username: 'mark.technician',
        client: mockClient,
      );

      expect(api.isAuthenticated, true);
      await api.logout();
      expect(api.isAuthenticated, false);
      expect(api.authToken, isNull);
      expect(api.currentUsername, isNull);
    });

    test('Throws ApiException and preserves session on failed logout()', () async {
      final mockClient = MockClient((request) async {
        throw http.ClientException('Connection reset by peer');
      });

      final api = MobileApiService(
        authToken: 'opaque_test_bearer_token',
        username: 'mark.technician',
        client: mockClient,
      );

      expect(api.isAuthenticated, true);
      expect(() => api.logout(), throwsA(isA<ApiException>()));
      expect(api.isAuthenticated, true);
      expect(api.authToken, 'opaque_test_bearer_token');
    });

    test('Encodes path components in asset QR lookup', () async {
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/assets/qr/gtq_v1_test%2Fencoded%20segment');
        return http.Response(
          jsonEncode({
            'id': 'ast_002',
            'serviceTag': 'GT-AST-2026-0002',
            'opaqueToken': 'gtq_v1_test/encoded segment',
            'assetType': 'Desktop',
            'makeModel': 'OptiPlex',
            'serialNumber': 'SN123',
            'department': 'IT',
            'location': 'HQ',
            'status': 'InService',
            'specifications': {},
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(client: mockClient);
      final asset = await api.lookupAssetByQrToken('gtq_v1_test/encoded segment');
      expect(asset.serviceTag, 'GT-AST-2026-0002');
    });
  });
}
