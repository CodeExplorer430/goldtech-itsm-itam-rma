import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:goldtech_field/main.dart';

void main() {
  testWidgets('bootstrap screen identifies planned field scope', (tester) async {
    await tester.pumpWidget(const GoldtechFieldApp());
    expect(find.text('Field Maintenance Companion'), findsOneWidget);
    expect(find.byIcon(Icons.qr_code_scanner), findsOneWidget);
  });
}
