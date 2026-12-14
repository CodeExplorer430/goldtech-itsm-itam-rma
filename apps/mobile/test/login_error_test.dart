import 'dart:convert';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/services/api_service.dart';

void main() {
  test('login HTTP 401 without detail preserves invalid_credentials message instead of session expired', () async {
    final mockClient = MockClient((request) async {
      expect(request.url.path, '/api/v1/auth/login');
      return http.Response(
        jsonEncode({'title': 'Invalid credentials', 'status': 401}),
        401,
        headers: {'content-type': 'application/problem+json'},
      );
    });

    final api = MobileApiService(client: mockClient);
    try {
      await api.login('tech-01@goldtech.example', 'wrong-password');
      fail('Expected ApiException on 401 login');
    } on ApiException catch (e) {
      expect(e.statusCode, 401);
      expect(e.code, 'invalid_credentials');
      expect(e.title, 'Invalid credentials');
      expect(e.detail, isNot(contains('re-authenticate your technician session')));
      expect(e.detail, contains('username'));
      expect(e.detail, contains('@goldtech.example'));
      expect(e.detail, isNot(contains('Use your full @goldtech.example email')));
    }
  });

  test('authenticated endpoint HTTP 401 without detail still reports Session Expired and revokes session', () async {
    bool unauthorizedCalled = false;
    final mockClient = MockClient((request) async {
      return http.Response(
        jsonEncode({'title': 'Unauthorized', 'status': 401}),
        401,
        headers: {'content-type': 'application/problem+json'},
      );
    });

    final api = MobileApiService(client: mockClient);
    api.onUnauthorized = () => unauthorizedCalled = true;
    api.setAuthSession('stale-token', username: 'tech-01@goldtech.example');

    try {
      await api.getMe();
      fail('Expected ApiException on 401 getMe');
    } on ApiException catch (e) {
      expect(e.statusCode, 401);
      expect(e.code, 'unauthenticated');
      expect(e.detail, 'Please re-authenticate your technician session.');
      expect(unauthorizedCalled, isTrue);
    }
  });
}
