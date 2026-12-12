import 'asset_model.dart';

/// Field task entry derived directly from a backend-scoped `AssetView` record
/// returned by `GET /api/v1/assets?limit=25`.
class FieldTaskModel {
  final String id;
  final String serviceTag;
  final String? description;
  final String? location;
  final String? condition;
  final String? custodianId;
  final String? technicianId;
  final int version;
  final DateTime? createdAt;
  final AssetModel asset;

  const FieldTaskModel({
    required this.id,
    required this.serviceTag,
    this.description,
    this.location,
    this.condition,
    this.custodianId,
    this.technicianId,
    required this.version,
    this.createdAt,
    required this.asset,
  });

  factory FieldTaskModel.fromAsset(AssetModel asset) {
    return FieldTaskModel(
      id: asset.id,
      serviceTag: asset.serviceTag,
      description: asset.description,
      location: asset.location,
      condition: asset.condition,
      custodianId: asset.custodianId,
      technicianId: asset.technicianId,
      version: asset.version,
      createdAt: asset.createdAt,
      asset: asset,
    );
  }

  factory FieldTaskModel.fromJson(Map<String, dynamic> json) {
    return FieldTaskModel.fromAsset(AssetModel.fromJson(json));
  }
}

/// Cursor-paginated page of assigned equipment returned by `GET /api/v1/assets`.
class FieldTaskPage {
  final List<FieldTaskModel> items;
  final String? nextCursor;

  const FieldTaskPage({
    required this.items,
    this.nextCursor,
  });

  bool get hasMore => nextCursor != null && nextCursor!.trim().isNotEmpty;
}
