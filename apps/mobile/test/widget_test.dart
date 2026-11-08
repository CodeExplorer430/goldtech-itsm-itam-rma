import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/main.dart';
import 'package:goldtech_field/services/api_service.dart';

void main() {
  testWidgets('GoldtechFieldApp boots to LoginScreen when unauthenticated', (tester) async {
    final mockClient = MockClient((request) async {
      return http.Response('{}', 200);
    });

    final api = MobileApiService(client: mockClient);

    await tester.pumpWidget(GoldtechFieldApp(apiService: api));
    await tester.pumpAndSettle();

    // Verify login view elements
    expect(find.text('Goldtech Field Companion'), findsOneWidget);
    expect(find.text('Technician Hardware Inspection & Maintenance Terminal'), findsOneWidget);
    expect(find.text('Sign In to Field Terminal'), findsOneWidget);
    expect(find.byType(TextFormField), findsNWidgets(2));
  });

  testWidgets('GoldtechFieldApp renders NavigationBar on phone width when authenticated', (tester) async {
    // Set phone viewport width (400x800)
    tester.view.physicalSize = const Size(400, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(() => tester.view.resetPhysicalSize());

    final mockClient = MockClient((request) async {
      return http.Response(
        jsonEncode([
          {
            'id': 'tsk_001',
            'taskNumber': 'TSK-2026-041',
            'title': 'Workstation 3 Barcode Scanner Inspection',
            'location': 'Warehouse Office B - Packing Station 3',
            'priority': 'High',
            'status': 'Pending',
            'relatedServiceTag': 'GT-AST-2026-0001',
            'scheduledDate': DateTime.now().toIso8601String(),
          }
        ]),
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

    // Verify app header and phone NavigationBar exist
    expect(find.text('Goldtech Field Terminal'), findsOneWidget);
    expect(find.text('Active Operator: mark.technician'), findsOneWidget);
    expect(find.byType(NavigationBar), findsOneWidget);
    expect(find.byType(NavigationRail), findsNothing);

    // Verify task list has loaded task card
    expect(find.byType(Card), findsWidgets);
    expect(find.text('Workstation 3 Barcode Scanner Inspection'), findsOneWidget);
  });

  testWidgets('GoldtechFieldApp renders NavigationRail on wide screen (>= 600dp)', (tester) async {
    // Set wide tablet/desktop viewport width (900x1200)
    tester.view.physicalSize = const Size(900, 1200);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(() => tester.view.resetPhysicalSize());

    final mockClient = MockClient((request) async {
      return http.Response(
        jsonEncode([]),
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

    // Verify wide screen renders NavigationRail instead of NavigationBar
    expect(find.byType(NavigationRail), findsOneWidget);
    expect(find.byType(NavigationBar), findsNothing);
  });
}
