import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/main.dart';
import 'package:goldtech_field/models/asset_model.dart';
import 'package:goldtech_field/screens/asset_detail_screen.dart';
import 'package:goldtech_field/screens/inspection_form_screen.dart';
import 'package:goldtech_field/screens/qr_scanner_screen.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

void main() {
  testWidgets('GoldtechFieldApp boots to LoginScreen when unauthenticated', (tester) async {
    final mockClient = MockClient((request) async => http.Response('{}', 200));
    final api = MobileApiService(client: mockClient);

    await tester.pumpWidget(GoldtechFieldApp(apiService: api));
    await tester.pumpAndSettle();

    expect(find.text('Goldtech Field'), findsOneWidget);
    expect(find.text('On-site equipment checks and QR lookup'), findsOneWidget);
    expect(find.text('Sign in to Goldtech Field'), findsOneWidget);
    expect(find.text('Authorized Goldtech IT technicians and supervisors only.'), findsOneWidget);
    expect(find.byType(TextFormField), findsNWidgets(2));
  });

  testWidgets('GoldtechFieldApp renders NavigationBar and /api/v1/assets tasks on phone width', (tester) async {
    tester.view.physicalSize = const Size(400, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(() => tester.view.resetPhysicalSize());

    final mockClient = MockClient((request) async {
      expect(request.url.path, '/api/v1/assets');
      expect(request.url.queryParameters['limit'], '25');
      return http.Response(
        jsonEncode({
          'items': [widgetAssetJson()],
          'nextCursor': null,
        }),
        200,
        headers: {'content-type': 'application/json'},
      );
    });

    final api = MobileApiService(
      authToken: 'mock_bearer_token',
      username: 'mark.technician',
      client: mockClient,
    );

    await tester.pumpWidget(GoldtechFieldApp(apiService: api));
    await tester.pumpAndSettle();

    expect(find.text('Goldtech Field'), findsOneWidget);
    expect(find.text('Signed in as: mark.technician'), findsOneWidget);
    expect(find.text('Assigned Equipment'), findsWidgets);
    expect(find.text('On-site checks and equipment details'), findsOneWidget);
    expect(find.text('Check Equipment'), findsOneWidget);
    expect(find.text('Scan Equipment QR'), findsOneWidget);
    expect(find.byType(NavigationBar), findsOneWidget);
    expect(find.byType(NavigationRail), findsNothing);
    expect(find.text('GT-IT-0027'), findsOneWidget);
    expect(find.text('Workstation 3 Barcode Scanner'), findsOneWidget);
  });

  testWidgets('GoldtechFieldApp renders NavigationRail on wide screen (>= 600dp)', (tester) async {
    tester.view.physicalSize = const Size(900, 1200);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(() => tester.view.resetPhysicalSize());

    final mockClient = MockClient((request) async {
      return http.Response(
        jsonEncode({'items': [], 'nextCursor': null}),
        200,
        headers: {'content-type': 'application/json'},
      );
    });

    final api = MobileApiService(
      authToken: 'mock_bearer_token',
      username: 'mark.technician',
      client: mockClient,
    );

    await tester.pumpWidget(GoldtechFieldApp(apiService: api));
    await tester.pumpAndSettle();

    expect(find.byType(NavigationRail), findsOneWidget);
    expect(find.byType(NavigationBar), findsNothing);
  });

  testWidgets('Dark theme renders adaptively using dark surface colors across tasks and detail screens', (tester) async {
    final mockClient = MockClient((request) async {
      if (request.url.path == '/api/v1/assets') {
        return http.Response(
          jsonEncode({'items': [widgetAssetJson()], 'nextCursor': null}),
          200,
          headers: {'content-type': 'application/json'},
        );
      }
      if (request.url.path == '/api/v1/assets/$sampleAssetId/inspections') {
        return http.Response(
          jsonEncode({'items': [], 'nextCursor': null}),
          200,
          headers: {'content-type': 'application/json'},
        );
      }
      if (request.url.path == '/api/v1/assets/$sampleAssetId/history') {
        return http.Response(
          jsonEncode({'items': [], 'nextCursor': null}),
          200,
          headers: {'content-type': 'application/json'},
        );
      }
      return http.Response('{}', 404);
    });

    final api = MobileApiService(
      authToken: 'mock_bearer_token',
      username: 'mark.technician',
      client: mockClient,
    );

    await tester.pumpWidget(
      GoldtechFieldApp(
        apiService: api,
        themeMode: ThemeMode.dark,
      ),
    );
    await tester.pumpAndSettle();

    final scaffold = tester.widget<Scaffold>(find.byType(Scaffold).first);
    final scaffoldContext = tester.element(find.byType(Scaffold).first);
    final theme = Theme.of(scaffoldContext);

    expect(theme.brightness, Brightness.dark);
    expect(theme.colorScheme.surface, const Color(0xFF152438));
    expect(theme.colorScheme.onSurface, const Color(0xFFEAF1FF));
    expect(scaffold.backgroundColor, isNull); // uses dark scaffoldBackgroundColor

    // Navigate to AssetDetailScreen by tapping Check Equipment
    await tester.tap(find.text('Check Equipment'));
    await tester.pumpAndSettle();

    expect(find.text('Custody & Assignment'), findsOneWidget);
    expect(find.text('Inspection History'), findsOneWidget);
    expect(find.text('No physical inspections recorded for this asset yet.'), findsOneWidget);
    expect(find.text('Equipment History'), findsOneWidget);
    expect(find.text('No equipment history recorded yet.'), findsOneWidget);
  });

  testWidgets('AssetDetailScreen renders honest absent values and real /inspections history', (tester) async {
    final mockClient = MockClient((request) async {
      if (request.url.path == '/api/v1/assets/$sampleAssetId/inspections') {
        return http.Response(
          jsonEncode({
            'items': [
              {
                'id': 15,
                'assetId': sampleAssetId,
                'actorId': 'ffffffff-1111-2222-3333-444444444444',
                'observation': 'Replaced thermal sensor and cleaned fans.',
                'conditionObserved': 'Fair',
                'at': '2026-11-06T12:30:00Z',
              }
            ],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      }
      if (request.url.path == '/api/v1/assets/$sampleAssetId/history') {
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
                'note': 'Assigned for scheduled on-site check',
                'version': 5,
                'at': '2026-11-05T09:00:00Z',
              }
            ],
            'nextCursor': null,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      }
      return http.Response('{}', 404);
    });

    final api = MobileApiService(authToken: 'token', client: mockClient);
    const partialAsset = AssetModel(
      id: sampleAssetId,
      serviceTag: 'GT-IT-0100',
      version: 5,
    );

    await tester.pumpWidget(
      MaterialApp(
        theme: GoldtechFieldApp.buildLightTheme(),
        home: AssetDetailScreen(asset: partialAsset, apiService: api),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Condition Not Recorded'), findsNWidgets(2));
    expect(find.text('No description recorded'), findsOneWidget);
    expect(find.text('No specifications recorded'), findsOneWidget);
    expect(find.text('Unassigned'), findsNWidgets(2));
    expect(find.text('Replaced thermal sensor and cleaned fans.'), findsOneWidget);
    expect(find.text('Fair'), findsOneWidget);
    expect(find.text('Equipment History'), findsOneWidget);
    expect(find.text('Technician Assigned'), findsOneWidget);
    expect(find.text('Assigned for scheduled on-site check'), findsOneWidget);
  });

  testWidgets('InspectionFormScreen reuses stable idempotencyKey across retry and preserves input on transient 503', (tester) async {
    final sentKeys = <String>[];
    final sentConditions = <String>[];
    var callCount = 0;

    final mockClient = MockClient((request) async {
      callCount++;
      sentKeys.add(request.headers['Idempotency-Key']!);
      final body = jsonDecode(request.body) as Map<String, dynamic>;
      sentConditions.add(body['conditionObserved'] as String);
      if (callCount == 1) {
        return http.Response(
          jsonEncode({
            'title': 'Service Unavailable',
            'status': 503,
            'detail': 'Temporary backend outage.',
            'code': 'service_unavailable',
          }),
          503,
          headers: {'content-type': 'application/problem+json'},
        );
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
        theme: GoldtechFieldApp.buildDarkTheme(),
        home: InspectionFormScreen(asset: asset, apiService: api),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Fair'));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byType(TextFormField),
      'Verified PSU voltage and reseated SATA cables.',
    );

    await tester.ensureVisible(find.text('Save On-site Check'));
    await tester.tap(find.text('Save On-site Check'));
    await tester.pumpAndSettle();

    // User input and selected condition are preserved and retry CTA appears after 503 failure
    expect(find.text('Verified PSU voltage and reseated SATA cables.'), findsOneWidget);
    expect(
      tester.widget<SegmentedButton<String>>(find.byKey(const Key('condition-selector'))).selected,
      {'Fair'},
    );
    expect(find.text('Retry On-site Check'), findsOneWidget);

    await tester.ensureVisible(find.text('Retry On-site Check'));
    await tester.tap(find.text('Retry On-site Check'));
    await tester.pumpAndSettle();

    expect(sentKeys, hasLength(2));
    expect(sentKeys[0], sentKeys[1]);
    expect(sentKeys[0], startsWith('insp-'));
    expect(sentConditions, ['Fair', 'Fair']);
  });

  testWidgets('QrScannerScreen manual dialog starts empty without legacy gtq_v1_ token', (tester) async {
    var serverCalled = false;
    final mockClient = MockClient((request) async {
      serverCalled = true;
      return http.Response('{}', 200);
    });

    final api = MobileApiService(authToken: 'token', client: mockClient);

    await tester.pumpWidget(
      MaterialApp(
        theme: GoldtechFieldApp.buildLightTheme(),
        home: QrScannerScreen(apiService: api),
      ),
    );
    await tester.pump();

    await tester.tap(find.text('Manual'));
    await tester.pumpAndSettle();

    final textField = tester.widget<TextField>(find.byType(TextField));
    expect(textField.controller?.text, isEmpty);
    expect(find.textContaining('gtq_v1_'), findsNothing);

    await tester.enterText(find.byType(TextField), 'invalid-token');
    await tester.tap(find.text('Lookup Asset'));
    await tester.pumpAndSettle();

    expect(serverCalled, isFalse);
    expect(find.text('Scan Resolution Failed'), findsOneWidget);
  });
}
