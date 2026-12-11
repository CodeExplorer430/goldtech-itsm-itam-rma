import 'dart:async';
import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/models/asset_model.dart';
import 'package:goldtech_field/models/inspection_model.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

void main() {
  group('AssetView / AssetModel Contract Parsing', () {
    test('AssetView.fromJson parses full OpenAPI AssetView without inventing absent fields', () {
      final json = fullAssetJson(
        version: '4',
        custodianId: null,
        technicianId: null,
        qrToken: null,
      );

      final asset = AssetView.fromJson(json);

      expect(asset.id, sampleAssetId);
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
        'id': sampleAssetId,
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
        () => AssetView.fromJson({'id': sampleAssetId, 'serviceTag': 'GT-IT-0001'}),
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
        expect(request.url.path, '/api/v1/assets/qr/$validHexToken');
        return http.Response(
          jsonEncode(fullAssetJson()),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final asset = await api.lookupAssetByQrToken('  gtq://asset/$validHexToken  ');

      expect(asset.serviceTag, 'GT-IT-0027');
      expect(asset.description, 'Dell Latitude 5440');
      expect(asset.version, 3);
    });

    test('Parses RFC 7807 ProblemDetails on 404, 403, and clears session on 401', () async {
      final storage = MemorySessionStorage()..token = 'stale_token';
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
        () => apiTimeout.lookupAssetByQrToken(validHexToken),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 504)),
      );

      final malformedClient = MockClient((request) async {
        return http.Response('{not valid json', 200);
      });
      final apiMalformed = MobileApiService(client: malformedClient);
      await expectLater(
        () => apiMalformed.lookupAssetByQrToken(validHexToken),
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
            'items': [fullAssetJson()],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final tasks = await api.getFieldTasks();

      expect(tasks, hasLength(1));
      expect(tasks.first.id, sampleAssetId);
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
        expect(request.url.path, '/api/v1/assets/$sampleAssetId/inspections');
        expect(request.url.queryParameters['limit'], '25');
        return http.Response(
          jsonEncode({
            'items': [
              {
                'id': 42,
                'assetId': sampleAssetId,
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
      final inspections = await api.getAssetInspections(sampleAssetId);

      expect(inspections, hasLength(1));
      expect(inspections.first.id, 42);
      expect(inspections.first.conditionObserved, 'Good');
      expect(inspections.first.observation, 'Fan intake cleaned and PSU tested.');
    });

    test('getAssetHistory() fetches AssetHistoryPage from /api/v1/assets/{id}/history', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'GET');
        expect(request.url.path, '/api/v1/assets/$sampleAssetId/history');
        expect(request.url.queryParameters['limit'], '25');
        return http.Response(
          jsonEncode({
            'items': [
              {
                'id': 9,
                'assetId': sampleAssetId,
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
      final history = await api.getAssetHistory(sampleAssetId);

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
        expect(request.url.path, '/api/v1/assets/$sampleAssetId/inspections');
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
          jsonEncode(fullAssetJson(version: 4)),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      const submission = InspectionSubmission(
        assetId: sampleAssetId,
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

    test('InspectionSubmission.toApiJson() omits unchecked checklist items and never fabricates Pass', () {
      const untouched = InspectionSubmission(
        assetId: sampleAssetId,
        conditionRating: 'Fair',
        observations: 'Checked asset sticker and enclosure.',
        version: 2,
      );
      final untouchedPayload = untouched.toApiJson();
      expect(untouchedPayload['conditionObserved'], 'Fair');
      expect(untouchedPayload['observation'], 'Checked asset sticker and enclosure.');
      expect(untouchedPayload['observation'], isNot(contains('Pass')));
      expect(untouchedPayload['observation'], isNot(contains('Checklist:')));

      const partial = InspectionSubmission(
        assetId: sampleAssetId,
        conditionRating: 'NeedsRepair',
        powerTestPassed: true,
        cablingIntact: false,
        cleanlinessPassed: null,
        observations: 'Loose HDMI port observed.',
        version: 2,
      );
      final partialPayload = partial.toApiJson();
      expect(partialPayload['conditionObserved'], 'NeedsRepair');
      expect(
        partialPayload['observation'],
        'Checklist: Power=Pass, Cabling=Issue. Loose HDMI port observed.',
      );
      expect(partialPayload['observation'], isNot(contains('Cleanliness')));
    });

    test('InspectionSubmission.toApiJson() rejects blank conditionRating or observations', () {
      const missingCondition = InspectionSubmission(
        assetId: sampleAssetId,
        conditionRating: '   ',
        observations: 'Physical tag confirmed.',
        version: 2,
      );
      expect(() => missingCondition.toApiJson(), throwsArgumentError);

      const missingObservations = InspectionSubmission(
        assetId: sampleAssetId,
        conditionRating: 'Good',
        powerTestPassed: true,
        observations: '   ',
        version: 2,
      );
      expect(() => missingObservations.toApiJson(), throwsArgumentError);
    });

    test('getFieldTasksPage() preserves nextCursor and sends after query parameter for next page', () async {
      const page2Cursor = '22222222-2222-3333-4444-555555555555';
      final requestedUrls = <Uri>[];
      final mockClient = MockClient((request) async {
        requestedUrls.add(request.url);
        if (request.url.queryParameters['after'] == null) {
          return http.Response(
            jsonEncode({
              'items': [fullAssetJson(serviceTag: 'GT-IT-0001')],
              'nextCursor': page2Cursor,
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response(
          jsonEncode({
            'items': [
              fullAssetJson(
                id: '22222222-2222-3333-4444-555555555555',
                serviceTag: 'GT-IT-0002',
              ),
            ],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final firstPage = await api.getFieldTasksPage();
      expect(firstPage.items, hasLength(1));
      expect(firstPage.items.first.serviceTag, 'GT-IT-0001');
      expect(firstPage.nextCursor, page2Cursor);
      expect(firstPage.hasMore, isTrue);

      final secondPage = await api.getFieldTasksPage(after: firstPage.nextCursor);
      expect(secondPage.items, hasLength(1));
      expect(secondPage.items.first.serviceTag, 'GT-IT-0002');
      expect(secondPage.nextCursor, isNull);
      expect(secondPage.hasMore, isFalse);

      expect(requestedUrls[0].queryParameters, {'limit': '25'});
      expect(requestedUrls[1].queryParameters, {'limit': '25', 'after': page2Cursor});
    });

    test('getAssetById() fetches latest AssetView from /api/v1/assets/{id}', () async {
      final mockClient = MockClient((request) async {
        expect(request.method, 'GET');
        expect(request.url.path, '/api/v1/assets/$sampleAssetId');
        return http.Response(
          jsonEncode(fullAssetJson(version: 7)),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final latest = await api.getAssetById(sampleAssetId);
      expect(latest.id, sampleAssetId);
      expect(latest.version, 7);
    });
  });
}
