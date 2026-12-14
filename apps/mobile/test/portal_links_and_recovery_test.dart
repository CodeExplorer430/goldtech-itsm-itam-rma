import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/main.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'package:goldtech_field/services/portal_links.dart';
import 'support/test_helpers.dart';

void main() {
  const apiBase = 'https://api.goldtech.example';
  const approvedOrigins = 'https://portal.goldtech.example;https://alt-portal.goldtech.example:8443';

  group('PortalLinks strict HTTPS & approved-origin validation', () {
    test('resolves all allowlisted paths against API origin and explicit approved origins', () {
      for (final path in PortalLinks.allowedPaths) {
        final fromApi = PortalLinks.resolvePortalUri(
          apiBaseUrl: apiBase,
          path: path,
          approvedPortalOrigins: approvedOrigins,
        );
        expect(fromApi, isNotNull);
        expect(fromApi.toString(), '$apiBase$path');

        final fromApproved = PortalLinks.resolvePortalUri(
          apiBaseUrl: apiBase,
          path: path,
          portalBaseUrl: 'https://portal.goldtech.example/',
          approvedPortalOrigins: approvedOrigins,
        );
        expect(fromApproved, isNotNull);
        expect(fromApproved.toString(), 'https://portal.goldtech.example$path');

        final validated = PortalLinks.tryValidatePortalUri(
          fromApproved,
          expectedPath: path,
          apiBaseUrl: apiBase,
          approvedPortalOrigins: approvedOrigins,
        );
        expect(validated, fromApproved);
      }
    });

    test('rejects HTTP, non-HTTPS schemes, query strings, fragments, userInfo, unapproved origins, and bad paths', () {
      const invalidPortalOrigins = [
        'http://portal.goldtech.example',
        'http://localhost:5173',
        'http://127.0.0.1:8080',
        'javascript:alert(1)',
        'file:///etc/passwd',
        'https://evil.example',
        'https://user:pass@portal.goldtech.example',
        'https://portal.goldtech.example?token=secret',
        'https://portal.goldtech.example?',
        'https://portal.goldtech.example#code=123',
        'https://portal.goldtech.example#',
        'https://portal.goldtech.example/nested',
        'not a uri',
      ];

      for (final badOrigin in invalidPortalOrigins) {
        expect(
          PortalLinks.resolvePortalUri(
            apiBaseUrl: apiBase,
            path: PortalLinks.forgotPasswordPath,
            portalBaseUrl: badOrigin,
            approvedPortalOrigins: approvedOrigins,
          ),
          isNull,
          reason: 'Expected origin "$badOrigin" to be rejected',
        );
      }

      const invalidPaths = [
        '',
        '/',
        '/accounts',
        '/admin',
        '/manual-intake',
        '/account/extra',
        '/forgot-password/',
        '/reset-password?code=secret',
        '/activate#token=secret',
      ];

      for (final badPath in invalidPaths) {
        expect(PortalLinks.isAllowedPath(badPath), isFalse);
        expect(
          PortalLinks.resolvePortalUri(
            apiBaseUrl: apiBase,
            path: badPath,
            portalBaseUrl: 'https://portal.goldtech.example',
            approvedPortalOrigins: approvedOrigins,
          ),
          isNull,
          reason: 'Expected path "$badPath" to be rejected',
        );
      }

      final invalidUris = [
        Uri.parse('http://portal.goldtech.example/forgot-password'),
        Uri.parse('https://evil.example/forgot-password'),
        Uri.parse('https://user:pass@portal.goldtech.example/forgot-password'),
        Uri.parse('https://portal.goldtech.example/forgot-password?token=secret'),
        Uri.parse('https://portal.goldtech.example/forgot-password?'),
        Uri.parse('https://portal.goldtech.example/forgot-password#frag'),
        Uri.parse('https://portal.goldtech.example/forgot-password#'),
        Uri.parse('https://portal.goldtech.example/account'),
      ];

      for (final badUri in invalidUris) {
        expect(
          PortalLinks.tryValidatePortalUri(
            badUri,
            expectedPath: PortalLinks.forgotPasswordPath,
            apiBaseUrl: apiBase,
            approvedPortalOrigins: approvedOrigins,
          ),
          isNull,
          reason: 'Expected URI "$badUri" to fail validation for /forgot-password',
        );
      }
    });

    test('openPortalPath never invokes launcher for invalid target and catches launcher errors', () async {
      var launchCalls = 0;
      final blocked = PortalLinks(
        apiBaseUrl: apiBase,
        portalBaseUrl: 'https://evil.example',
        approvedPortalOrigins: approvedOrigins,
        launcher: (_) async {
          launchCalls++;
          return true;
        },
      );

      expect(await blocked.openPortalPath(PortalLinks.forgotPasswordPath), isFalse);
      expect(launchCalls, 0);

      final throwing = PortalLinks(
        apiBaseUrl: apiBase,
        launcher: (_) async => throw StateError('No browser available'),
      );
      expect(await throwing.openPortalPath(PortalLinks.accountSecurityPath), isFalse);
    });
  });

  group('Additive /api/v1/auth/me compatibility and new account problem codes', () {
    test('login, getMe, and restoreVerifiedSession tolerate additive /auth/me JSON fields', () async {
      final storage = TestSessionStorage();
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({
              'accessToken': 'additive_token_123',
              'tokenType': 'Bearer',
              'expiresAt': '2026-12-15T00:00:00Z',
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({
              'id': 'ffffffff-1111-2222-3333-444444444444',
              'roles': ['Technician', 'AccountAdmin'],
              'username': 'tech.sample@goldtech.example',
              'displayName': 'Sample Technician',
              'department': 'Field Operations',
              'accessCategory': 'Intern',
              'accessExpiresAt': '2027-06-30T23:59:59Z',
              'reauthenticatedAt': '2026-12-14T14:00:00Z',
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(
        baseUrl: apiBase,
        client: mockClient,
        sessionStorage: storage,
      );

      await api.login('tech.sample@goldtech.example', 'LongEnoughPassphrase123!');
      expect(api.isAuthenticated, isTrue);
      expect(api.currentUserId, 'ffffffff-1111-2222-3333-444444444444');
      expect(api.currentRoles, ['Technician', 'AccountAdmin']);

      final me = await api.getMe();
      expect(me['accessCategory'], 'Intern');
      expect(me['displayName'], 'Sample Technician');

      final restored = await api.restoreVerifiedSession();
      expect(restored.isAuthenticated, isTrue);
      expect(api.currentRoles, ['Technician', 'AccountAdmin']);
    });

    test('maps generic 401 invalid credentials, reauthentication_required, and invalid_or_expired_credential safely', () async {
      final responses = <String, ({int status, String title, String? code})>{
        '/api/v1/auth/login': (status: 401, title: 'Invalid credentials', code: null),
        '/api/v1/auth/me': (status: 403, title: 'Problem', code: 'reauthentication_required'),
        '/api/v1/assets/$sampleAssetId': (status: 400, title: 'Problem', code: 'invalid_or_expired_credential'),
      };

      final mockClient = MockClient((request) async {
        final spec = responses[request.url.path]!;
        final payload = <String, Object?>{'title': spec.title, 'status': spec.status};
        if (spec.code != null) {
          payload['code'] = spec.code;
        }
        return http.Response(
          jsonEncode(payload),
          spec.status,
          headers: {'content-type': 'application/problem+json'},
        );
      });

      final api = MobileApiService(
        baseUrl: apiBase,
        authToken: 'active_token',
        roles: const ['Technician'],
        client: mockClient,
      );

      await expectLater(
        () => api.login('jane.santos', 'SomePassword12345'),
        throwsA(
          isA<ApiException>()
              .having((e) => e.statusCode, 'statusCode', 401)
              .having((e) => e.code, 'code', 'invalid_credentials')
              .having((e) => e.detail, 'detail', contains('username'))
              .having((e) => e.detail, 'detail', isNot(contains('Use your full @goldtech.example email'))),
        ),
      );

      api.setAuthSession('active_token', username: 'jane.santos', roles: const ['Technician']);
      await expectLater(
        () => api.getMe(),
        throwsA(
          isA<ApiException>()
              .having((e) => e.code, 'code', 'reauthentication_required')
              .having((e) => e.detail, 'detail', contains('re-authenticate')),
        ),
      );

      await expectLater(
        () => api.getAssetById(sampleAssetId),
        throwsA(
          isA<ApiException>()
              .having((e) => e.code, 'code', 'invalid_or_expired_credential')
              .having((e) => e.detail, 'detail', contains('invalid or has expired')),
        ),
      );
    });
  });

  group('Widget integration — Login recovery link, signed-in account link, failure handling, and revoked-session return', () {
    testWidgets('LoginScreen forgot-password link opens validated /forgot-password URL and handles launch failure', (tester) async {
      final launched = <Uri>[];
      var shouldSucceed = true;
      final portalLinks = PortalLinks(
        apiBaseUrl: apiBase,
        portalBaseUrl: 'https://portal.goldtech.example',
        approvedPortalOrigins: approvedOrigins,
        launcher: (uri) async {
          launched.add(uri);
          return shouldSucceed;
        },
      );
      final api = MobileApiService(
        baseUrl: apiBase,
        client: MockClient((_) async => http.Response('', 404)),
      );

      await tester.pumpWidget(GoldtechFieldApp(apiService: api, portalLinks: portalLinks));
      await tester.pumpAndSettle();

      expect(find.text('e.g. jane.santos or tech-01@goldtech.example'), findsOneWidget);

      final forgotButton = find.text('Forgot password? (Open Portal)');
      expect(forgotButton, findsOneWidget);

      await tester.ensureVisible(forgotButton);
      await tester.tap(forgotButton);
      await tester.pumpAndSettle();

      expect(launched, [Uri.parse('https://portal.goldtech.example/forgot-password')]);
      expect(find.byType(SnackBar), findsNothing);

      // Simulate browser launch failure: sanitized feedback is shown.
      shouldSucceed = false;
      await tester.tap(forgotButton);
      await tester.pumpAndSettle();

      expect(
        find.text('Could not open the Goldtech Web Portal. Contact your IT administrator or open the portal in your browser.'),
        findsOneWidget,
      );
    });

    testWidgets('Signed-in MainFieldNavigation account action opens /account and handles launch failure', (tester) async {
      final launched = <Uri>[];
      var shouldSucceed = true;
      final portalLinks = PortalLinks(
        apiBaseUrl: apiBase,
        portalBaseUrl: 'https://portal.goldtech.example',
        approvedPortalOrigins: approvedOrigins,
        launcher: (uri) async {
          launched.add(uri);
          return shouldSucceed;
        },
      );
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/assets') {
          return http.Response(
            jsonEncode({'items': [widgetAssetJson()], 'nextCursor': null}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(
        baseUrl: apiBase,
        authToken: 'signed_in_token',
        username: 'tech.sample@goldtech.example',
        roles: const ['Technician'],
        client: mockClient,
      );

      await tester.pumpWidget(GoldtechFieldApp(apiService: api, portalLinks: portalLinks));
      await tester.pumpAndSettle();

      final accountAction = find.byTooltip('My Account / Change Password');
      expect(accountAction, findsOneWidget);

      await tester.tap(accountAction);
      await tester.pumpAndSettle();

      expect(launched, [Uri.parse('https://portal.goldtech.example/account')]);
      expect(find.byType(SnackBar), findsNothing);

      shouldSucceed = false;
      await tester.tap(accountAction);
      await tester.pumpAndSettle();

      expect(
        find.text('Could not open the Goldtech Web Portal account page. Open the portal in your browser instead.'),
        findsOneWidget,
      );
    });

    testWidgets('Revoked session 401 returns cleanly to LoginScreen with forgot-password link available', (tester) async {
      final launched = <Uri>[];
      final storage = TestSessionStorage(token: 'revoked_after_pwd_change', username: 'tech.sample@goldtech.example');
      final mockClient = MockClient((request) async {
        return http.Response(
          jsonEncode({'title': 'Unauthorized', 'status': 401, 'code': 'session_revoked'}),
          401,
          headers: {'content-type': 'application/problem+json'},
        );
      });
      final portalLinks = PortalLinks(
        apiBaseUrl: apiBase,
        launcher: (uri) async {
          launched.add(uri);
          return true;
        },
      );
      final api = MobileApiService(
        baseUrl: apiBase,
        authToken: 'revoked_after_pwd_change',
        username: 'tech.sample@goldtech.example',
        roles: const ['Technician'],
        client: mockClient,
        sessionStorage: storage,
      );

      await tester.pumpWidget(GoldtechFieldApp(apiService: api, portalLinks: portalLinks));
      await tester.pumpAndSettle();

      expect(find.byType(MainFieldNavigation), findsNothing);
      expect(find.text('Sign in to Goldtech Field'), findsOneWidget);
      expect(find.text('Session expired or was replaced. Please sign in again.'), findsOneWidget);
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);

      final forgotButton = find.text('Forgot password? (Open Portal)');
      await tester.ensureVisible(forgotButton);
      await tester.tap(forgotButton);
      await tester.pumpAndSettle();
      expect(launched, [Uri.parse('$apiBase/forgot-password')]);
    });
  });
}
