import 'package:flutter_test/flutter_test.dart';
import 'package:goldtech_field/models/inspection_model.dart';
import 'package:goldtech_field/services/api_service.dart';

void main() {
  group('MobileApiService & QR Validation Tests', () {
    late MobileApiService api;

    setUp(() {
      api = MobileApiService();
    });

    test('Rejects QR codes that lack gtq_v1_ prefix', () async {
      expect(
        () => api.lookupAssetByQrToken('https://random-url.com/something'),
        throwsA(isA<ApiException>().having((e) => e.statusCode, 'statusCode', 400)),
      );
    });

    test('Resolves valid asset token with standard opaque identifier', () async {
      final asset = await api.lookupAssetByQrToken('gtq://asset/gtq_v1_8f9e0a2b');
      expect(asset.serviceTag, 'GT-AST-2026-0001');
      expect(asset.makeModel, 'Dell Latitude 5440');
      expect(asset.department, 'Logistics');
    });

    test('Formats inspection submission correctly', () {
      const submission = InspectionSubmission(
        assetId: 'ast_001',
        conditionRating: 'Good',
        powerTestPassed: true,
        cablingIntact: true,
        cleanlinessPassed: true,
        observations: 'Routine inspection passed.',
      );

      final json = submission.toJson();
      expect(json['assetId'], 'ast_001');
      expect(json['conditionRating'], 'Good');
      expect(json['powerTestPassed'], true);
      expect(json['cablingIntact'], true);
      expect(json['cleanlinessPassed'], true);
      expect(json['observations'], 'Routine inspection passed.');
      expect(json['timestamp'], isNotNull);
    });
  });
}
