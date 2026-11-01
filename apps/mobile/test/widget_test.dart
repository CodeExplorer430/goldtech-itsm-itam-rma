import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:goldtech_field/main.dart';

void main() {
  testWidgets('GoldtechFieldApp boots and renders navigation tabs', (tester) async {
    await tester.pumpWidget(const GoldtechFieldApp());
    await tester.pumpAndSettle();

    // Verify app header and navigation tabs exist
    expect(find.text('Assigned Field Tasks'), findsOneWidget);
    expect(find.text('Field Tasks'), findsOneWidget);
    expect(find.text('Scan QR'), findsOneWidget);

    // Verify task list has loaded dev tasks
    expect(find.byType(Card), findsWidgets);
  });
}
