import 'dart:async';
import 'dart:convert';
import 'dart:io';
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

const _testAssetId = '11111111-2222-3333-4444-555555555555';

class _TestSessionStorage implements SessionStorage {
  String? token;
  String? username;
  int clearCalls = 0;

  _TestSessionStorage({this.token, this.username});

  @override
  Future<({String? token, String? username})> readSession() async {
    return (token: token, username: username);
  }

  @override
  Future<void> writeSession({required String token, String? username}) async {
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

Map<String, dynamic> _assetJson({
  String id = _testAssetId,
  String serviceTag = 'GT-IT-0027',
  String? description = 'Workstation 3 Barcode Scanner',
  String? location = 'Warehouse Office B - Packing Station 3',
  String? condition = 'Good',
  String? specifications = 'USB-C 2D Imager',
  int version = 2,
}) {
  return {
    'id': id,
    'serviceTag': serviceTag,
    'description': ?description,
    'specifications': ?specifications,
    'condition': ?condition,
    'location': ?location,
    'custodianId': null,
    'technicianId': 'ffffffff-1111-2222-3333-444444444444',
    'version': version,
    'createdAt': '2026-11-05T08:00:00Z',
    'qrToken': null,
  };
}

void main() {
  testWidgets('GoldtechFieldApp boots to LoginScreen when unauthenticated', (tester) async {
    final mockClient = MockClient((request) async => http.Response('{}', 200));
    final api = MobileApiService(client: mockClient);

    await tester.pumpWidget(GoldtechFieldApp(apiService: api));
    await tester.pumpAndSettle();

    expect(find.text('Goldtech Field Companion'), findsOneWidget);
    expect(find.text('Technician Hardware Inspection & Maintenance Terminal'), findsOneWidget);
    expect(find.text('Sign In to Field Terminal'), findsOneWidget);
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
          'items': [_assetJson()],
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

    expect(find.text('Goldtech Field Terminal'), findsOneWidget);
    expect(find.text('Active Operator: mark.technician'), findsOneWidget);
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
          jsonEncode({'items': [_assetJson()], 'nextCursor': null}),
          200,
          headers: {'content-type': 'application/json'},
        );
      }
      if (request.url.path == '/api/v1/assets/$_testAssetId/inspections') {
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

    // Navigate to AssetDetailScreen by tapping Inspect Asset
    await tester.tap(find.text('Inspect Asset'));
    await tester.pumpAndSettle();

    expect(find.text('Custody & Assignment'), findsOneWidget);
    expect(find.text('Inspection History'), findsOneWidget);
    expect(find.text('No physical inspections recorded for this asset yet.'), findsOneWidget);
  });

  testWidgets('AssetDetailScreen renders honest absent values and real /inspections history', (tester) async {
    final mockClient = MockClient((request) async {
      expect(request.url.path, '/api/v1/assets/$_testAssetId/inspections');
      return http.Response(
        jsonEncode({
          'items': [
            {
              'id': 15,
              'assetId': _testAssetId,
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
    });

    final api = MobileApiService(authToken: 'token', client: mockClient);
    const partialAsset = AssetModel(
      id: _testAssetId,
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
  });

  testWidgets('InspectionFormScreen reuses stable idempotencyKey across retry and preserves input on 401', (tester) async {
    final sentKeys = <String>[];
    var callCount = 0;

    final mockClient = MockClient((request) async {
      callCount++;
      sentKeys.add(request.headers['Idempotency-Key']!);
      if (callCount == 1) {
        return http.Response(
          jsonEncode({
            'title': 'Session Expired',
            'status': 401,
            'detail': 'Please re-authenticate.',
            'code': 'unauthenticated',
          }),
          401,
          headers: {'content-type': 'application/problem+json'},
        );
      }
      return http.Response(
        jsonEncode(_assetJson(version: 3)),
        200,
        headers: {'content-type': 'application/json'},
      );
    });

    final api = MobileApiService(authToken: 'token', client: mockClient);
    final asset = AssetModel.fromJson(_assetJson(version: 2));

    await tester.pumpWidget(
      MaterialApp(
        theme: GoldtechFieldApp.buildDarkTheme(),
        home: InspectionFormScreen(asset: asset, apiService: api),
      ),
    );
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byType(TextFormField),
      'Verified PSU voltage and reseated SATA cables.',
    );

    await tester.ensureVisible(find.text('Submit Inspection Report'));
    await tester.tap(find.text('Submit Inspection Report'));
    await tester.pumpAndSettle();

    // User input is preserved and retry CTA appears after 401 failure
    expect(find.text('Verified PSU voltage and reseated SATA cables.'), findsOneWidget);
    expect(find.text('Retry Inspection Submission'), findsOneWidget);

    await tester.ensureVisible(find.text('Retry Inspection Submission'));
    await tester.tap(find.text('Retry Inspection Submission'));
    await tester.pumpAndSettle();

    expect(sentKeys, hasLength(2));
    expect(sentKeys[0], sentKeys[1]);
    expect(sentKeys[0], startsWith('insp-'));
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

  group('Restored-Session Role Validation & AuthGate Fail-Closed Guards', () {
    testWidgets('AuthGate fails closed to LoginScreen on revoked 401 restored session', (tester) async {
      final storage = _TestSessionStorage(token: 'revoked_token', username: 'mark.technician');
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
      final storage = _TestSessionStorage(token: 'requester_token', username: 'mark.technician');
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
        final storage = _TestSessionStorage(token: 'bad_token', username: 'mark.technician');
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
        final storage = _TestSessionStorage(token: 'cached_offline_token', username: 'mark.technician');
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
      final storage = _TestSessionStorage(token: 'valid_tech_token', username: 'mark.technician');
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
            jsonEncode({'items': [_assetJson()], 'nextCursor': null}),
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
      final storage = _TestSessionStorage(token: 'raced_token', username: 'mark.technician');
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
      final storage = _TestSessionStorage(token: 'active_token', username: 'mark.technician');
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
