/// Parses an OpenAPI int64 field represented as either an integer/num or numeric string.
int parseInt64(dynamic raw, String fieldName) {
  if (raw is int) return raw;
  if (raw is num) return raw.toInt();
  if (raw is String) {
    final parsed = int.tryParse(raw.trim());
    if (parsed != null) return parsed;
  }
  throw FormatException('Missing or invalid integer field: $fieldName');
}

String _requireNonEmptyString(Map<String, dynamic> json, String key) {
  final value = json[key];
  if (value is String && value.trim().isNotEmpty) {
    return value;
  }
  throw FormatException('Missing or invalid string field: $key');
}

String? _optionalString(Map<String, dynamic> json, String key) {
  final value = json[key];
  if (value == null) return null;
  if (value is String) return value;
  throw FormatException('Invalid string field: $key');
}

DateTime? _optionalDateTime(Map<String, dynamic> json, String key) {
  final value = json[key];
  if (value == null) return null;
  if (value is String && value.trim().isNotEmpty) {
    return DateTime.parse(value);
  }
  throw FormatException('Invalid date-time field: $key');
}

/// Alias matching the OpenAPI AssetView contract name.
typedef AssetView = AssetModel;

/// Represents an internal asset returned by OpenAPI `AssetView`.
class AssetModel {
  final String id;
  final String serviceTag;
  final String? description;
  final String? specifications;
  final String? condition;
  final String? location;
  final String? custodianId;
  final String? technicianId;
  final int version;
  final DateTime? createdAt;
  final String? qrToken;

  const AssetModel({
    required this.id,
    required this.serviceTag,
    this.description,
    this.specifications,
    this.condition,
    this.location,
    this.custodianId,
    this.technicianId,
    required this.version,
    this.createdAt,
    this.qrToken,
  });

  factory AssetModel.fromJson(Map<String, dynamic> json) {
    return AssetModel(
      id: _requireNonEmptyString(json, 'id'),
      serviceTag: _requireNonEmptyString(json, 'serviceTag'),
      description: _optionalString(json, 'description'),
      specifications: _optionalString(json, 'specifications'),
      condition: _optionalString(json, 'condition'),
      location: _optionalString(json, 'location'),
      custodianId: _optionalString(json, 'custodianId'),
      technicianId: _optionalString(json, 'technicianId'),
      version: parseInt64(json['version'], 'version'),
      createdAt: _optionalDateTime(json, 'createdAt'),
      qrToken: _optionalString(json, 'qrToken'),
    );
  }

  Map<String, dynamic> toJson() {
    return {
      'id': id,
      'serviceTag': serviceTag,
      'description': description,
      'specifications': specifications,
      'condition': condition,
      'location': location,
      'custodianId': custodianId,
      'technicianId': technicianId,
      'version': version,
      'createdAt': createdAt?.toUtc().toIso8601String(),
      'qrToken': qrToken,
    };
  }
}

/// Immutable audit history entry returned by `GET /api/v1/assets/{id}/history`.
class AssetHistoryEntry {
  final int id;
  final String assetId;
  final String actorId;
  final String action;
  final String? previousUserId;
  final String? newUserId;
  final String? note;
  final int version;
  final DateTime? at;

  const AssetHistoryEntry({
    required this.id,
    required this.assetId,
    required this.actorId,
    required this.action,
    this.previousUserId,
    this.newUserId,
    this.note,
    required this.version,
    this.at,
  });

  factory AssetHistoryEntry.fromJson(Map<String, dynamic> json) {
    return AssetHistoryEntry(
      id: parseInt64(json['id'], 'id'),
      assetId: _requireNonEmptyString(json, 'assetId'),
      actorId: _requireNonEmptyString(json, 'actorId'),
      action: _requireNonEmptyString(json, 'action'),
      previousUserId: _optionalString(json, 'previousUserId'),
      newUserId: _optionalString(json, 'newUserId'),
      note: _optionalString(json, 'note'),
      version: parseInt64(json['version'], 'version'),
      at: _optionalDateTime(json, 'at'),
    );
  }
}
