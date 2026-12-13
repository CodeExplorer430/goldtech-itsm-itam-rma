import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/main.dart';
import 'package:goldtech_field/models/asset_model.dart';
import 'package:goldtech_field/screens/inspection_form_screen.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

void main() {
  group('InspectionFormScreen Validation, Session Safety & Network Resilience', () {
    testWidgets('blocks submission without selected condition with inline error and zero API requests', (tester) async {
      var apiCalls = 0;
      final mockClient = MockClient((request) async {
        apiCalls++;
        return http.Response(jsonEncode(widgetAssetJson(version: 3)), 200);
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

      await tester.pumpWidget(
        MaterialApp(
          theme: GoldtechFieldApp.buildLightTheme(),
          home: InspectionFormScreen(asset: asset, apiService: api),
        ),
      );
      await tester.pumpAndSettle();

      final selector = tester.widget<SegmentedButton<String>>(
        find.byKey(const Key('condition-selector')),
      );
      expect(selector.selected, isEmpty);

      await tester.enterText(
        find.byType(TextFormField),
        'Checked enclosure and physical ports.',
      );

      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pumpAndSettle();

      expect(find.text('Please select the observed equipment condition.'), findsOneWidget);
      expect(apiCalls, 0);

      // Selecting a condition clears the inline condition error immediately.
      await tester.ensureVisible(find.text('Fair'));
      await tester.tap(find.text('Fair'));
      await tester.pumpAndSettle();

      expect(find.text('Please select the observed equipment condition.'), findsNothing);
    });

    testWidgets('explicit condition selection submits Good, Fair, Poor, and NeedsRepair accurately', (tester) async {
      const options = <(String, String)>[
        ('Good', 'Good'),
        ('Fair', 'Fair'),
        ('Poor', 'Poor'),
        ('Repair', 'NeedsRepair'),
      ];

      for (final (buttonLabel, expectedCondition) in options) {
        Map<String, dynamic>? submittedBody;
        final mockClient = MockClient((request) async {
          expect(request.method, 'POST');
          expect(request.url.path, '/api/v1/assets/$sampleAssetId/inspections');
          submittedBody = jsonDecode(request.body) as Map<String, dynamic>;
          return http.Response(
            jsonEncode(widgetAssetJson(version: 3)),
            200,
            headers: {'content-type': 'application/json'},
          );
        });

        final api = MobileApiService(authToken: 'token', client: mockClient);
        final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

        await tester.pumpWidget(
          MaterialApp(
            key: ValueKey('app-$expectedCondition'),
            theme: GoldtechFieldApp.buildLightTheme(),
            home: Builder(
              builder: (context) => ElevatedButton(
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute(
                    builder: (_) => InspectionFormScreen(
                      asset: asset,
                      apiService: api,
                    ),
                  ),
                ),
                child: const Text('Launch Form'),
              ),
            ),
          ),
        );
        await tester.tap(find.text('Launch Form'));
        await tester.pumpAndSettle();

        expect(
          tester.widget<SegmentedButton<String>>(find.byKey(const Key('condition-selector'))).selected,
          isEmpty,
        );

        await tester.tap(find.text(buttonLabel));
        await tester.pumpAndSettle();

        await tester.enterText(
          find.byType(TextFormField),
          'Recorded observed condition $expectedCondition.',
        );
        await tester.ensureVisible(find.text('Save On-site Check'));
        await tester.tap(find.text('Save On-site Check'));
        await tester.pumpAndSettle();

        expect(submittedBody, isNotNull);
        expect(submittedBody!['conditionObserved'], expectedCondition);
        expect(submittedBody!['observation'], 'Recorded observed condition $expectedCondition.');
      }
    });

    testWidgets('blocks blank observations with inline validation error and zero API requests', (tester) async {
      var apiCalls = 0;
      final mockClient = MockClient((request) async {
        apiCalls++;
        return http.Response(jsonEncode(widgetAssetJson(version: 3)), 200);
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

      await tester.pumpWidget(
        MaterialApp(
          theme: GoldtechFieldApp.buildLightTheme(),
          home: InspectionFormScreen(asset: asset, apiService: api),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Good'));
      await tester.pumpAndSettle();

      await tester.enterText(find.byType(TextFormField), '   ');
      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pumpAndSettle();

      expect(find.text('Observation is required (1–4000 characters).'), findsOneWidget);
      expect(apiCalls, 0);
    });

    testWidgets('401 session expiry clears session, invokes unauthorized handler, and avoids unauthenticated retry', (tester) async {
      final storage = MemorySessionStorage(token: 'active_token', username: 'mark.technician');
      var postCalls = 0;
      var unauthorizedCalls = 0;

      final mockClient = MockClient((request) async {
        postCalls++;
        return http.Response(
          jsonEncode({
            'title': 'Unauthorized',
            'status': 401,
            'detail': 'Session expired.',
            'code': 'session_revoked',
          }),
          401,
          headers: {'content-type': 'application/problem+json'},
        );
      });

      final api = MobileApiService(
        authToken: 'active_token',
        username: 'mark.technician',
        client: mockClient,
        sessionStorage: storage,
        onUnauthorized: () => unauthorizedCalls++,
      );
      final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

      await tester.pumpWidget(
        MaterialApp(
          theme: GoldtechFieldApp.buildLightTheme(),
          home: InspectionFormScreen(asset: asset, apiService: api),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Poor'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextFormField), 'Thermal throttling under load.');

      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pumpAndSettle();

      expect(postCalls, 1);
      expect(unauthorizedCalls, 1);
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);
      expect(storage.clearCalls, 1);
      // Form state is not corrupted and no stale error/retry CTA invites unauthenticated writes.
      expect(find.text('Thermal throttling under load.'), findsOneWidget);
      expect(
        tester.widget<SegmentedButton<String>>(find.byKey(const Key('condition-selector'))).selected,
        {'Poor'},
      );
      expect(find.text('Retry On-site Check'), findsNothing);

      // Tapping Save while unauthenticated does not send a second unauthenticated API call.
      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pumpAndSettle();
      expect(postCalls, 1);
    });

    testWidgets('401 during InspectionFormScreen inside AuthGate returns cleanly to LoginScreen', (tester) async {
      final storage = MemorySessionStorage(token: 'active_token', username: 'mark.technician');
      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/assets') {
          return http.Response(
            jsonEncode({'items': [widgetAssetJson(version: 2)], 'nextCursor': null}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/assets/$sampleAssetId/inspections' && request.method == 'GET') {
          return http.Response(jsonEncode({'items': [], 'nextCursor': null}), 200);
        }
        if (request.url.path == '/api/v1/assets/$sampleAssetId/history') {
          return http.Response(jsonEncode({'items': [], 'nextCursor': null}), 200);
        }
        if (request.url.path == '/api/v1/assets/$sampleAssetId/inspections' && request.method == 'POST') {
          return http.Response(
            jsonEncode({'title': 'Unauthorized', 'status': 401, 'code': 'session_revoked'}),
            401,
            headers: {'content-type': 'application/problem+json'},
          );
        }
        return http.Response('{}', 404);
      });

      final api = MobileApiService(
        authToken: 'active_token',
        username: 'mark.technician',
        userId: 'ffffffff-1111-2222-3333-444444444444',
        roles: const ['Technician'],
        client: mockClient,
        sessionStorage: storage,
      );

      await tester.pumpWidget(GoldtechFieldApp(apiService: api));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Check Equipment'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Record On-site Check'));
      await tester.tap(find.text('Record On-site Check'));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Fair'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextFormField), 'Fan grille cleaned on site.');
      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pumpAndSettle();

      expect(find.text('Sign in to Goldtech Field'), findsOneWidget);
      expect(find.text('Session expired or was replaced. Please sign in again.'), findsOneWidget);
      expect(find.textContaining('Submission failed'), findsNothing);
      expect(api.isAuthenticated, isFalse);
      expect(storage.token, isNull);
    });

    testWidgets('concurrent logout during submit discards delayed response without popping or writing stale UI', (tester) async {
      final postCompleter = Completer<http.Response>();
      var popped = false;

      final mockClient = MockClient((request) async {
        if (request.url.path == '/api/v1/assets/$sampleAssetId/inspections') {
          return postCompleter.future;
        }
        if (request.url.path == '/api/v1/auth/logout') {
          return http.Response('', 204);
        }
        return http.Response('{}', 404);
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

      await tester.pumpWidget(
        MaterialApp(
          theme: GoldtechFieldApp.buildLightTheme(),
          home: Builder(
            builder: (context) => ElevatedButton(
              onPressed: () async {
                final result = await Navigator.push<AssetModel>(
                  context,
                  MaterialPageRoute(
                    builder: (_) => InspectionFormScreen(asset: asset, apiService: api),
                  ),
                );
                if (result != null) popped = true;
              },
              child: const Text('Open Form'),
            ),
          ),
        ),
      );
      await tester.tap(find.text('Open Form'));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Good'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextFormField), 'Routine dock check complete.');

      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pump();

      await api.logout();
      postCompleter.complete(
        http.Response(
          jsonEncode(widgetAssetJson(version: 3)),
          200,
          headers: {'content-type': 'application/json'},
        ),
      );
      await tester.pumpAndSettle();

      expect(api.isAuthenticated, isFalse);
      expect(popped, isFalse);
      expect(find.byType(InspectionFormScreen), findsOneWidget);
      expect(find.text('On-site check saved.'), findsNothing);
      expect(find.textContaining('v3'), findsNothing);
    });

    testWidgets('concurrent logout during stale refresh discards delayed asset update', (tester) async {
      final refreshCompleter = Completer<http.Response>();

      final mockClient = MockClient((request) async {
        if (request.method == 'POST' && request.url.path == '/api/v1/assets/$sampleAssetId/inspections') {
          return http.Response(
            jsonEncode({
              'title': 'Precondition Failed',
              'status': 412,
              'detail': 'Asset version changed.',
              'code': 'stale_version',
            }),
            412,
            headers: {'content-type': 'application/problem+json'},
          );
        }
        if (request.method == 'GET' && request.url.path == '/api/v1/assets/$sampleAssetId') {
          return refreshCompleter.future;
        }
        if (request.url.path == '/api/v1/auth/logout') {
          return http.Response('', 204);
        }
        return http.Response('{}', 404);
      });

      final api = MobileApiService(authToken: 'token', client: mockClient);
      final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

      await tester.pumpWidget(
        MaterialApp(
          theme: GoldtechFieldApp.buildLightTheme(),
          home: InspectionFormScreen(asset: asset, apiService: api),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Fair'));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextFormField), 'Battery swelling noticed.');

      await tester.ensureVisible(find.text('Save On-site Check'));
      await tester.tap(find.text('Save On-site Check'));
      await tester.pumpAndSettle();
      expect(find.text('Refresh equipment'), findsOneWidget);

      await tester.ensureVisible(find.text('Refresh equipment'));
      await tester.tap(find.text('Refresh equipment'));
      await tester.pump();

      await api.logout();
      refreshCompleter.complete(
        http.Response(
          jsonEncode(widgetAssetJson(version: 5)),
          200,
          headers: {'content-type': 'application/json'},
        ),
      );
      await tester.pumpAndSettle();

      expect(api.isAuthenticated, isFalse);
      expect(find.textContaining('v5'), findsNothing);
      expect(find.textContaining('v2'), findsWidgets);
      expect(find.text('Equipment updated to v5. Your notes were kept.'), findsNothing);
    });

    testWidgets('offline SocketException and ClientException preserve notes, condition, and idempotency key on retry', (tester) async {
      final scenarios = <(String, Exception, String)>[
        ('socket', const SocketException('Network unreachable'), 'Network Unavailable'),
        ('client', http.ClientException('Connection reset by peer'), 'Connection Failed'),
      ];

      for (final (tag, networkError, expectedErrorTitle) in scenarios) {
        final sentKeys = <String>[];
        final sentPayloads = <Map<String, dynamic>>[];
        var attempts = 0;

        final mockClient = MockClient((request) async {
          attempts++;
          sentKeys.add(request.headers['Idempotency-Key']!);
          sentPayloads.add(jsonDecode(request.body) as Map<String, dynamic>);
          if (attempts == 1) {
            throw networkError;
          }
          return http.Response(
            jsonEncode(widgetAssetJson(version: 3)),
            200,
            headers: {'content-type': 'application/json'},
          );
        });

        final api = MobileApiService(authToken: 'token', client: mockClient);
        final asset = AssetModel.fromJson(widgetAssetJson(version: 2));

        await tester.pumpWidget(
          MaterialApp(
            key: ValueKey('app-offline-$tag'),
            theme: GoldtechFieldApp.buildLightTheme(),
            home: Builder(
              builder: (context) => ElevatedButton(
                onPressed: () => Navigator.push(
                  context,
                  MaterialPageRoute(
                    builder: (_) => InspectionFormScreen(
                      asset: asset,
                      apiService: api,
                    ),
                  ),
                ),
                child: const Text('Launch Form'),
              ),
            ),
          ),
        );
        await tester.tap(find.text('Launch Form'));
        await tester.pumpAndSettle();

        await tester.tap(find.text('Repair'));
        await tester.pumpAndSettle();
        await tester.enterText(
          find.byType(TextFormField),
          'Power brick flickers intermittently ($tag).',
        );

        await tester.ensureVisible(find.text('Save On-site Check'));
        await tester.tap(find.text('Save On-site Check'));
        await tester.pumpAndSettle();

        expect(find.textContaining(expectedErrorTitle), findsWidgets);
        expect(find.text('Retry On-site Check'), findsOneWidget);
        expect(find.text('Power brick flickers intermittently ($tag).'), findsOneWidget);
        expect(
          tester.widget<SegmentedButton<String>>(find.byKey(const Key('condition-selector'))).selected,
          {'NeedsRepair'},
        );

        ScaffoldMessenger.of(tester.element(find.byType(Scaffold))).clearSnackBars();
        await tester.pumpAndSettle();

        await tester.ensureVisible(find.text('Retry On-site Check'));
        await tester.tap(find.text('Retry On-site Check'));
        await tester.pumpAndSettle();

        expect(attempts, 2);
        expect(sentKeys, hasLength(2));
        expect(sentKeys[0], sentKeys[1]);
        expect(sentKeys[0], startsWith('insp-'));
        expect(sentPayloads[0]['conditionObserved'], 'NeedsRepair');
        expect(sentPayloads[1]['conditionObserved'], 'NeedsRepair');
        expect(sentPayloads[0]['observation'], 'Power brick flickers intermittently ($tag).');
        expect(sentPayloads[1]['observation'], 'Power brick flickers intermittently ($tag).');
      }
    });
  });
}
