import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/models/asset_model.dart';
import 'package:goldtech_field/screens/asset_detail_screen.dart';
import 'package:goldtech_field/screens/qr_scanner_screen.dart';
import 'package:goldtech_field/services/api_service.dart';

import 'support/test_helpers.dart';

AssetModel _sampleAsset({String? technicianId = 'tech-1'}) {
  return AssetModel(
    id: '11111111-1111-1111-1111-111111111111',
    serviceTag: 'GT-IT-0042',
    description: 'Dell OptiPlex 7010',
    specifications: '16GB RAM / 512GB NVMe',
    condition: 'Good',
    location: 'HQ Floor 2',
    custodianId: 'emp-1',
    technicianId: technicianId,
    version: 3,
    createdAt: DateTime.utc(2026, 12, 1, 8),
  );
}

Future<MobileApiService> _signedInService({
  required String userId,
  required List<String> roles,
  required MockClient client,
}) async {
  final storage = MemorySessionStorage();
  final service = MobileApiService(
    baseUrl: 'https://staging.goldtech.example',
    client: client,
    sessionStorage: storage,
  );
  await service.login('field.user', 'ValidPass123!');
  expect(service.currentUserId, userId);
  expect(service.currentRoles, roles);
  return service;
}

MockClient _authAndDetailClient({
  required String userId,
  required List<String> roles,
}) {
  return MockClient((request) async {
    if (request.url.path == '/api/v1/auth/login') {
      return http.Response(
        jsonEncode({'accessToken': 'tok-$userId', 'expiresAt': '2026-12-14T00:00:00Z'}),
        200,
        headers: {'content-type': 'application/json'},
      );
    }
    if (request.url.path == '/api/v1/auth/me') {
      return http.Response(
        jsonEncode({'id': userId, 'roles': roles}),
        200,
        headers: {'content-type': 'application/json'},
      );
    }
    if (request.url.path.endsWith('/inspections') || request.url.path.endsWith('/history')) {
      return http.Response(
        jsonEncode({'items': [], 'nextCursor': null}),
        200,
        headers: {'content-type': 'application/json'},
      );
    }
    return http.Response('{"title":"not_found","status":404}', 404,
        headers: {'content-type': 'application/problem+json'});
  });
}

void main() {
  group('F-24 — Mobile inspection eligibility gating', () {
    test('canSubmitOnSiteInspection allows only assigned Technician (including dual-role)', () {
      expect(
        canSubmitOnSiteInspection(
          roles: const ['Technician'],
          currentUserId: 'tech-1',
          assetTechnicianId: 'tech-1',
        ),
        isTrue,
      );
      expect(
        canSubmitOnSiteInspection(
          roles: const ['Supervisor', 'Technician'],
          currentUserId: 'tech-1',
          assetTechnicianId: 'tech-1',
        ),
        isTrue,
      );
      expect(
        canSubmitOnSiteInspection(
          roles: const ['Supervisor'],
          currentUserId: 'tech-1',
          assetTechnicianId: 'tech-1',
        ),
        isFalse,
      );
      expect(
        canSubmitOnSiteInspection(
          roles: const ['Technician'],
          currentUserId: 'tech-2',
          assetTechnicianId: 'tech-1',
        ),
        isFalse,
      );
      expect(
        canSubmitOnSiteInspection(
          roles: const ['Technician'],
          currentUserId: 'tech-1',
          assetTechnicianId: null,
        ),
        isFalse,
      );
    });

    testWidgets('AssetDetailScreen hides Record On-site Check for Supervisor and unassigned Technician, shows for assigned Technician', (tester) async {
      final supervisorService = await _signedInService(
        userId: 'sup-1',
        roles: const ['Supervisor'],
        client: _authAndDetailClient(userId: 'sup-1', roles: const ['Supervisor']),
      );
      await tester.pumpWidget(MaterialApp(
        home: AssetDetailScreen(asset: _sampleAsset(technicianId: 'tech-1'), apiService: supervisorService),
      ));
      await tester.pumpAndSettle();
      expect(find.text('Record On-site Check'), findsNothing);
      expect(find.textContaining('Read-only view:'), findsOneWidget);

      final unassignedTech = await _signedInService(
        userId: 'tech-2',
        roles: const ['Technician'],
        client: _authAndDetailClient(userId: 'tech-2', roles: const ['Technician']),
      );
      await tester.pumpWidget(MaterialApp(
        home: AssetDetailScreen(asset: _sampleAsset(technicianId: 'tech-1'), apiService: unassignedTech),
      ));
      await tester.pumpAndSettle();
      expect(find.text('Record On-site Check'), findsNothing);
      expect(find.textContaining('assigned to this equipment'), findsOneWidget);

      final assignedTech = await _signedInService(
        userId: 'tech-1',
        roles: const ['Technician'],
        client: _authAndDetailClient(userId: 'tech-1', roles: const ['Technician']),
      );
      await tester.pumpWidget(MaterialApp(
        home: AssetDetailScreen(asset: _sampleAsset(technicianId: 'tech-1'), apiService: assignedTech),
      ));
      await tester.pumpAndSettle();
      expect(find.text('Record On-site Check'), findsOneWidget);
    });
  });

  group('F-25 — QR scanner bounded single-operation & awaited error dialog', () {
    testWidgets('suppresses duplicate scans while error dialog is open and resumes cleanly after dismissal', (tester) async {
      final validToken = 'a' * 64;
      int qrLookupCalls = 0;
      final firstLookupCompleter = Completer<http.Response>();

      final client = MockClient((request) async {
        if (request.url.path == '/api/v1/auth/login') {
          return http.Response(
            jsonEncode({'accessToken': 'tok-tech', 'expiresAt': '2026-12-14T00:00:00Z'}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/auth/me') {
          return http.Response(
            jsonEncode({'id': 'tech-1', 'roles': ['Technician']}),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (request.url.path == '/api/v1/assets/qr/$validToken') {
          qrLookupCalls += 1;
          if (qrLookupCalls == 1) {
            return firstLookupCompleter.future;
          }
          return http.Response(
            jsonEncode({'title': 'Asset not found', 'status': 404, 'code': 'not_found'}),
            404,
            headers: {'content-type': 'application/problem+json'},
          );
        }
        return http.Response('{}', 404);
      });

      final service = await _signedInService(
        userId: 'tech-1',
        roles: const ['Technician'],
        client: client,
      );

      late Future<void> Function(String) triggerScan;
      await tester.pumpWidget(MaterialApp(
        home: QrScannerScreen(
          apiService: service,
          scannerBuilder: (context, onRawToken) {
            triggerScan = onRawToken;
            return const SizedBox.expand();
          },
        ),
      ));

      // Fire 3 rapid duplicate frames while first lookup is still in flight.
      unawaited(triggerScan(validToken));
      unawaited(triggerScan(validToken));
      unawaited(triggerScan(validToken));
      await tester.pump();
      expect(qrLookupCalls, 1);

      // Complete first lookup with 404 -> error dialog opens; processing guard must stay active!
      firstLookupCompleter.complete(
        http.Response(
          jsonEncode({'title': 'Asset not found', 'status': 404, 'code': 'not_found'}),
          404,
          headers: {'content-type': 'application/problem+json'},
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('Scan Resolution Failed'), findsOneWidget);

      // Rapid frames while dialog is open must NOT spawn extra API calls or stacked dialogs.
      unawaited(triggerScan(validToken));
      unawaited(triggerScan(validToken));
      await tester.pump();
      expect(qrLookupCalls, 1);
      expect(find.text('Scan Resolution Failed'), findsOneWidget);

      // Dismissing dialog restores scanning so a legitimate subsequent scan executes once.
      await tester.tap(find.text('Dismiss & Rescan'));
      await tester.pumpAndSettle();
      expect(find.text('Scan Resolution Failed'), findsNothing);

      unawaited(triggerScan(validToken));
      await tester.pumpAndSettle();
      expect(qrLookupCalls, 2);
      expect(find.text('Scan Resolution Failed'), findsOneWidget);
    });
  });

  group('F-26 — Android fail-closed release signing configuration', () {
    test('build.gradle.kts removes implicit release debug signing and enforces fail-closed gate', () {
      final gradleFile = File('android/app/build.gradle.kts');
      expect(gradleFile.existsSync(), isTrue);
      final content = gradleFile.readAsStringSync();
      expect(content, isNot(contains('signingConfig = signingConfigs.getByName("debug")')));
      expect(content, contains('goldtechAllowTestSigning'));
      expect(content, contains('GOLDTECH_ANDROID_KEYSTORE_PATH'));
      expect(content, contains('throw GradleException'));
    });
  });
}
