import 'dart:async';
import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/services/api_service.dart';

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

      await api.login('second.tech', 'Password123!');
      expect(api.authToken, 'newer_valid_token');
      expect(api.currentUsername, 'second.tech');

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

      final apiOwned = MobileApiService(baseUrl: 'https://api.goldtech.local/');
      expect(apiOwned.baseUrl, 'https://api.goldtech.local');
      apiOwned.dispose();
      expect(apiOwned.isClosed, isTrue);
      apiOwned.close();
    });
  });
}
