import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:goldtech_field/main.dart';
import 'package:goldtech_field/models/asset_model.dart';
import 'package:goldtech_field/screens/inspection_form_screen.dart';
import 'package:goldtech_field/screens/task_list_screen.dart';
import 'package:goldtech_field/services/api_service.dart';
import 'support/test_helpers.dart';

void main() {
  testWidgets('InspectionFormScreen defaults checklist items to Not checked and does not serialize Pass when untouched', (tester) async {
    Map<String, dynamic>? submittedPayload;

    final mockClient = MockClient((request) async {
      expect(request.method, 'POST');
      expect(request.url.path, '/api/v1/assets/$sampleAssetId/inspections');
      submittedPayload = jsonDecode(request.body) as Map<String, dynamic>;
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
        theme: GoldtechFieldApp.buildLightTheme(),
        home: InspectionFormScreen(asset: asset, apiService: api),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Equipment Condition'), findsOneWidget);
    expect(find.text('On-site Checklist'), findsOneWidget);
    expect(find.text('Power and startup'), findsOneWidget);
    expect(find.text('Cables, ports, and peripherals'), findsOneWidget);
    expect(find.text('Cooling and cleanliness'), findsOneWidget);
    expect(find.text('Field Observations'), findsOneWidget);

    // Condition starts explicitly unselected (no implicit 'Good' default).
    final conditionSelector = tester.widget<SegmentedButton<String>>(
      find.byKey(const Key('condition-selector')),
    );
    expect(conditionSelector.selected, isEmpty);

    // Verify all 3 checklist rows default to Not checked (selected: true).
    for (final keyName in ['checklist-power', 'checklist-cabling', 'checklist-cleanliness']) {
      final notCheckedChip = tester.widget<ChoiceChip>(
        find.descendant(
          of: find.byKey(Key(keyName)),
          matching: find.widgetWithText(ChoiceChip, 'Not checked'),
        ),
      );
      final passChip = tester.widget<ChoiceChip>(
        find.descendant(
          of: find.byKey(Key(keyName)),
          matching: find.widgetWithText(ChoiceChip, 'Pass'),
        ),
      );
      expect(notCheckedChip.selected, isTrue);
      expect(passChip.selected, isFalse);
    }

    await tester.tap(find.text('Good'));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byType(TextFormField),
      'Verified physical service tag at warehouse desk.',
    );

    await tester.ensureVisible(find.text('Save On-site Check'));
    await tester.tap(find.text('Save On-site Check'));
    await tester.pumpAndSettle();

    expect(submittedPayload, isNotNull);
    expect(submittedPayload!['conditionObserved'], 'Good');
    expect(submittedPayload!['observation'], 'Verified physical service tag at warehouse desk.');
    expect(submittedPayload!['observation'], isNot(contains('Pass')));
    expect(submittedPayload!['observation'], isNot(contains('Checklist:')));
  });

  testWidgets('TaskListScreen paginates assigned equipment via nextCursor and Load more button', (tester) async {
    const cursorPage2 = '22222222-2222-3333-4444-555555555555';
    final requestedQueries = <Map<String, String>>[];

    final mockClient = MockClient((request) async {
      expect(request.url.path, '/api/v1/assets');
      requestedQueries.add(request.url.queryParameters);

      if (request.url.queryParameters['after'] == null) {
        return http.Response(
          jsonEncode({
            'items': [
              fullAssetJson(
                id: '11111111-2222-3333-4444-555555555551',
                serviceTag: 'GT-IT-0001',
                description: 'Warehouse Desk Terminal 1',
              ),
            ],
            'nextCursor': cursorPage2,
          }),
          200,
          headers: {'content-type': 'application/json'},
        );
      }

      return http.Response(
        jsonEncode({
          'items': [
            fullAssetJson(
              id: '22222222-2222-3333-4444-555555555552',
              serviceTag: 'GT-IT-0002',
              description: 'Receiving Dock Label Printer',
            ),
          ],
          'nextCursor': null,
        }),
        200,
        headers: {'content-type': 'application/json'},
      );
    });

    final api = MobileApiService(authToken: 'token', client: mockClient);

    await tester.pumpWidget(
      MaterialApp(
        theme: GoldtechFieldApp.buildLightTheme(),
        home: TaskListScreen(apiService: api, onOpenScanner: () {}),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('GT-IT-0001'), findsOneWidget);
    expect(find.text('GT-IT-0002'), findsNothing);
    expect(find.text('Load more'), findsOneWidget);

    await tester.ensureVisible(find.text('Load more'));
    await tester.tap(find.text('Load more'));
    await tester.pumpAndSettle();

    expect(find.text('GT-IT-0001'), findsOneWidget);
    expect(find.text('GT-IT-0002'), findsOneWidget);
    expect(find.text('Receiving Dock Label Printer'), findsOneWidget);
    expect(find.text('Load more'), findsNothing);
    expect(requestedQueries, [
      {'limit': '25'},
      {'limit': '25', 'after': cursorPage2},
    ]);
  });

  testWidgets('InspectionFormScreen refreshes stale 412 equipment in place while preserving typed notes and condition', (tester) async {
    final sentIfMatch = <String>[];
    final sentIdempotencyKeys = <String>[];
    final sentObservations = <String>[];
    final sentConditions = <String>[];
    var postAttempts = 0;
    var getAssetCalls = 0;

    final mockClient = MockClient((request) async {
      if (request.method == 'POST' && request.url.path == '/api/v1/assets/$sampleAssetId/inspections') {
        postAttempts++;
        sentIfMatch.add(request.headers['If-Match']!);
        sentIdempotencyKeys.add(request.headers['Idempotency-Key']!);
        final body = jsonDecode(request.body) as Map<String, dynamic>;
        sentObservations.add(body['observation'] as String);
        sentConditions.add(body['conditionObserved'] as String);

        if (postAttempts == 1) {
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
          jsonEncode(widgetAssetJson(version: 6)),
          200,
          headers: {'content-type': 'application/json'},
        );
      }

      if (request.method == 'GET' && request.url.path == '/api/v1/assets/$sampleAssetId') {
        getAssetCalls++;
        return http.Response(
          jsonEncode(widgetAssetJson(version: 5)),
          200,
          headers: {'content-type': 'application/json'},
        );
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

    // Select condition explicitly, mark one checklist item as Issue found, and type observations.
    await tester.tap(find.text('Poor'));
    await tester.pumpAndSettle();

    final cablingIssueChip = find.descendant(
      of: find.byKey(const Key('checklist-cabling')),
      matching: find.widgetWithText(ChoiceChip, 'Issue found'),
    );
    await tester.ensureVisible(cablingIssueChip);
    await tester.tap(cablingIssueChip);
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byType(TextFormField),
      'USB-C port feels loose when scanner cable moves.',
    );

    await tester.ensureVisible(find.text('Save On-site Check'));
    await tester.tap(find.text('Save On-site Check'));
    await tester.pumpAndSettle();

    // 412 stale version shows in-place refresh CTA and preserves typed notes + condition.
    expect(find.text('Refresh equipment'), findsOneWidget);
    expect(find.text('USB-C port feels loose when scanner cable moves.'), findsOneWidget);
    expect(
      tester.widget<SegmentedButton<String>>(find.byKey(const Key('condition-selector'))).selected,
      {'Poor'},
    );

    await tester.ensureVisible(find.text('Refresh equipment'));
    await tester.tap(find.text('Refresh equipment'));
    await tester.pumpAndSettle();

    expect(getAssetCalls, 1);
    expect(find.text('Refresh equipment'), findsNothing);
    expect(find.textContaining('v5'), findsOneWidget);
    expect(find.text('USB-C port feels loose when scanner cable moves.'), findsOneWidget);
    expect(
      tester.widget<SegmentedButton<String>>(find.byKey(const Key('condition-selector'))).selected,
      {'Poor'},
    );

    // Dismiss the confirmation snackbar and resubmit with updated If-Match: "5".
    ScaffoldMessenger.of(tester.element(find.byType(Scaffold))).clearSnackBars();
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Save On-site Check'));
    await tester.tap(find.text('Save On-site Check'));
    await tester.pumpAndSettle();

    expect(postAttempts, 2);
    expect(sentIfMatch, ['"2"', '"5"']);
    expect(sentConditions, ['Poor', 'Poor']);
    expect(sentIdempotencyKeys[0], isNot(sentIdempotencyKeys[1]));
    expect(
      sentObservations,
      [
        'Checklist: Cabling=Issue. USB-C port feels loose when scanner cable moves.',
        'Checklist: Cabling=Issue. USB-C port feels loose when scanner cable moves.',
      ],
    );
  });
}
