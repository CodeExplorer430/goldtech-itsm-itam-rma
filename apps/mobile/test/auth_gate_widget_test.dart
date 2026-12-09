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
  group('Restored-Session Role Validation & AuthGate Fail-Closed Guards', () {
    testWidgets('AuthGate fails closed to LoginScreen on revoked 401 restored session', (tester) async {
      final storage = TestSessionStorage(token: 'revoked_token', username: 'mark.technician');
      final mockClient = MockClient((request) async {
        expect(request.url.path, '/api/v1/auth/me');
        return http.Response(
          jsonEncode({'title': 'Unauthorized', 'status': 401, 'code': 'session_revoked'}),
          401,
          headers: {'content-type': 'application/problem+json'},
        );
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      await tester.pumpWidget(GoldtechFieldApp(apiService: api));
      await tester.pumpAndSettle();

      expect(find.text('Sign In to Field Terminal'), findsOneWidget);
      expect(find.text('Goldtech Field Terminal'), findsNothing);
      expect(find.text('Previous session expired or was revoked. Please sign in again.'), findsOneWidget);
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);
    });

    testWidgets('AuthGate fails closed and revokes when restored session role changed to Requester', (tester) async {
      final storage = TestSessionStorage(token: 'requester_token', username: 'mark.technician');
      var logoutCalled = false;
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({'id': 'ffffffff-1111-2222-3333-444444444444', 'roles': ['Requester']}),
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
      await tester.pumpWidget(GoldtechFieldApp(apiService: api));
      await tester.pumpAndSettle();

      expect(logoutCalled, isTrue);
      expect(find.text('Sign In to Field Terminal'), findsOneWidget);
      expect(find.text('Goldtech Field Terminal'), findsNothing);
      expect(find.text('Access denied: Technician role is required to operate this field terminal.'), findsOneWidget);
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);
    });

    testWidgets('AuthGate fails closed on empty roles or malformed /me response', (tester) async {
      for (final body in [
        jsonEncode({'id': 'ffffffff-1111-2222-3333-444444444444', 'roles': []}),
        'not-json',
      ]) {
        final storage = TestSessionStorage(token: 'bad_token', username: 'mark.technician');
        final mockClient = MockClient((request) async {
          if (request.url.path == '/api/v1/auth/me') {
            return http.Response(body, 200, headers: {'content-type': 'application/json'});
          }
          return http.Response('', 204);
        });

        final api = MobileApiService(client: mockClient, sessionStorage: storage);
        await tester.pumpWidget(GoldtechFieldApp(apiService: api));
        await tester.pumpAndSettle();

        expect(find.text('Sign In to Field Terminal'), findsOneWidget);
        expect(find.text('Goldtech Field Terminal'), findsNothing);
        expect(api.isAuthenticated, isFalse);
        expect(storage.token, isNull);
      }
    });

    testWidgets('AuthGate fails closed on 503 or SocketException without allowing offline navigation', (tester) async {
      for (final handler in <Future<http.Response> Function(http.Request)>[
        (_) async => http.Response('Service Unavailable', 503),
        (_) async => throw const SocketException('Offline'),
      ]) {
        final storage = TestSessionStorage(token: 'cached_offline_token', username: 'mark.technician');
        final api = MobileApiService(client: MockClient(handler), sessionStorage: storage);

        await tester.pumpWidget(GoldtechFieldApp(apiService: api));
        await tester.pumpAndSettle();

        expect(find.text('Sign In to Field Terminal'), findsOneWidget);
        expect(find.text('Goldtech Field Terminal'), findsNothing);
        expect(
          find.text('Could not verify your saved session because the server is unavailable. Please sign in again.'),
          findsOneWidget,
        );
        expect(api.isAuthenticated, isFalse);
        expect(storage.token, isNull);
      }
    });

    testWidgets('AuthGate opens MainFieldNavigation only after verified Technician /me response', (tester) async {
      final storage = TestSessionStorage(token: 'valid_tech_token', username: 'mark.technician');
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({'id': 'ffffffff-1111-2222-3333-444444444444', 'roles': ['Technician']}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/assets') {
          return http.Response(
            jsonEncode({'items': [widgetAssetJson()], 'nextCursor': null}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response('', 404);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      await tester.pumpWidget(GoldtechFieldApp(apiService: api));
      await tester.pumpAndSettle();

      expect(find.text('Goldtech Field Terminal'), findsOneWidget);
      expect(find.text('Active Operator: mark.technician'), findsOneWidget);
      expect(find.text('GT-IT-0027'), findsOneWidget);
    });

    testWidgets('AuthGate stays on LoginScreen when logout races an in-flight restore', (tester) async {
      final storage = TestSessionStorage(token: 'raced_token', username: 'mark.technician');
      final meCompleter = Completer<http.Response>();
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/me') {
          return meCompleter.future;
        }
        return http.Response('', 204);
      });

      final api = MobileApiService(client: mockClient, sessionStorage: storage);
      await tester.pumpWidget(GoldtechFieldApp(apiService: api));
      await tester.pump();

      expect(find.byType(CircularProgressIndicator), findsOneWidget);

      await api.logout();
      meCompleter.complete(
        http.Response(
          jsonEncode({'id': 'ffffffff-1111-2222-3333-444444444444', 'roles': ['Technician']}),
          200,
          headers: {'content-type': 'application/json'},
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Sign In to Field Terminal'), findsOneWidget);
      expect(find.text('Goldtech Field Terminal'), findsNothing);
      expect(api.isAuthenticated, isFalse);
    });

    testWidgets('Active session returns to LoginScreen with notice on 401 and LoginScreen blocks Requester', (tester) async {
      final storage = TestSessionStorage(token: 'active_token', username: 'mark.technician');
      var assetsCallCount = 0;
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/assets') {
          assetsCallCount++;
          return http.Response(
            jsonEncode({'title': 'Unauthorized', 'status': 401, 'code': 'session_revoked'}),
            401,
            headers: {'content-type': 'application/problem+json'},
          );
        }
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({'accessToken': 'req_token', 'tokenType': 'Bearer', 'expiresAt': '2026-11-03T04:00:00Z'}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({'id': 'bbbbbbbb-1111-2222-3333-444444444444', 'roles': ['Requester']}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/logout') {
          return http.Response('', 204);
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

      expect(assetsCallCount, 1);
      expect(find.text('Sign In to Field Terminal'), findsOneWidget);
      expect(find.text('Session expired or was replaced. Please sign in again.'), findsOneWidget);
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);

      await tester.enterText(find.byType(TextFormField).at(0), 'alice.requester');
      await tester.enterText(find.byType(TextFormField).at(1), 'Password123!');
      await tester.tap(find.text('Sign In to Field Terminal'));
      await tester.pumpAndSettle();

      expect(find.text('Access denied: Technician role is required to operate this field terminal.'), findsOneWidget);
      expect(find.text('Goldtech Field Terminal'), findsNothing);
      expect(storage.token, isNull);
    });
  });
}
