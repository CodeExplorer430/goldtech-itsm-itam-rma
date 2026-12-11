import 'asset_model.dart';

/// Payload submitted to `POST /api/v1/assets/{id}/inspections`.
class InspectionSubmission {
  final String assetId;
  final String conditionRating; // 'Good', 'Fair', 'Poor', 'NeedsRepair'
  /// Tri-state checklist items: `null` = Not checked, `true` = Pass, `false` = Issue found.
  final bool? powerTestPassed;
  final bool? cablingIntact;
  final bool? cleanlinessPassed;
  final String observations;
  final int version;

  const InspectionSubmission({
    required this.assetId,
    required this.conditionRating,
    this.powerTestPassed,
    this.cablingIntact,
    this.cleanlinessPassed,
    required this.observations,
    this.version = 1,
  });

  /// OpenAPI `InspectAsset` schema: `{ "observation": string, "conditionObserved": string }`.
  /// Only explicitly checked items (`true` or `false`) are serialized so unchecked items
  /// never fabricate a "Pass" attestation, and both condition and observations must be non-empty.
  Map<String, dynamic> toApiJson() {
    final condition = conditionRating.trim();
    if (condition.isEmpty) {
      throw ArgumentError.value(
        conditionRating,
        'conditionRating',
        'Observed equipment condition is required.',
      );
    }

    final notes = observations.trim();
    if (notes.isEmpty) {
      throw ArgumentError.value(
        observations,
        'observations',
        'Inspection observations are required.',
      );
    }

    final checkedItems = <String>[];
    if (powerTestPassed != null) {
      checkedItems.add('Power=${powerTestPassed! ? 'Pass' : 'Issue'}');
    }
    if (cablingIntact != null) {
      checkedItems.add('Cabling=${cablingIntact! ? 'Pass' : 'Issue'}');
    }
    if (cleanlinessPassed != null) {
      checkedItems.add('Cleanliness=${cleanlinessPassed! ? 'Pass' : 'Issue'}');
    }

    final String combined;
    if (checkedItems.isEmpty) {
      combined = notes;
    } else {
      final checklistSummary = 'Checklist: ${checkedItems.join(', ')}.';
      combined = '$checklistSummary $notes';
    }
    final bounded = combined.length > 4000 ? combined.substring(0, 4000) : combined;
    return {
      'observation': bounded,
      'conditionObserved': condition,
    };
  }
}

/// Persisted inspection record returned by `GET /api/v1/assets/{id}/inspections`.
class AssetInspection {
  final int id;
  final String assetId;
  final String actorId;
  final String observation;
  final String conditionObserved;
  final DateTime? at;

  const AssetInspection({
    required this.id,
    required this.assetId,
    required this.actorId,
    required this.observation,
    required this.conditionObserved,
    this.at,
  });

  factory AssetInspection.fromJson(Map<String, dynamic> json) {
    final assetId = json['assetId'];
    final actorId = json['actorId'];
    final observation = json['observation'];
    final conditionObserved = json['conditionObserved'];
    final atRaw = json['at'];

    if (assetId is! String || assetId.trim().isEmpty) {
      throw const FormatException('Missing or invalid AssetInspection.assetId');
    }
    if (actorId is! String || actorId.trim().isEmpty) {
      throw const FormatException('Missing or invalid AssetInspection.actorId');
    }
    if (observation is! String) {
      throw const FormatException('Missing or invalid AssetInspection.observation');
    }
    if (conditionObserved is! String) {
      throw const FormatException('Missing or invalid AssetInspection.conditionObserved');
    }

    DateTime? parsedAt;
    if (atRaw is String && atRaw.trim().isNotEmpty) {
      parsedAt = DateTime.parse(atRaw);
    }

    return AssetInspection(
      id: parseInt64(json['id'], 'id'),
      assetId: assetId,
      actorId: actorId,
      observation: observation,
      conditionObserved: conditionObserved,
      at: parsedAt,
    );
  }
}
