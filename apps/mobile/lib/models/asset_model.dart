class AssetModel {
  final String id;
  final String serviceTag;
  final String opaqueToken;
  final String assetType;
  final String makeModel;
  final String serialNumber;
  final String department;
  final String location;
  final String status;
  final Map<String, String> specifications;
  final String? assignedUser;
  final String? lastInspectionDate;
  final int version;

  const AssetModel({
    required this.id,
    required this.serviceTag,
    required this.opaqueToken,
    required this.assetType,
    required this.makeModel,
    required this.serialNumber,
    required this.department,
    required this.location,
    required this.status,
    required this.specifications,
    this.assignedUser,
    this.lastInspectionDate,
    this.version = 1,
  });

  factory AssetModel.fromJson(Map<String, dynamic> json) {
    return AssetModel(
      id: json['id'] as String,
      serviceTag: json['serviceTag'] as String,
      opaqueToken: json['opaqueToken'] as String? ?? json['qrToken'] as String? ?? 'gtq_v1_${json['id']}',
      assetType: json['assetType'] as String? ?? 'Equipment',
      makeModel: json['makeModel'] as String? ?? json['description'] as String? ?? 'Standard Hardware',
      serialNumber: json['serialNumber'] as String? ?? 'SN-UNASSIGNED',
      department: json['department'] as String? ?? json['assignedDepartment'] as String? ?? 'General',
      location: json['location'] as String? ?? 'Main Facility',
      status: json['status'] as String? ?? json['condition'] as String? ?? 'InService',
      specifications: json['specifications'] is Map
          ? (json['specifications'] as Map<String, dynamic>).map((k, v) => MapEntry(k, v.toString()))
          : (json['specifications'] is String ? {'spec': json['specifications'] as String} : {}),
      assignedUser: json['assignedUser'] as String? ?? json['assignedToUser'] as String? ?? json['custodianId'] as String?,
      lastInspectionDate: json['lastInspectionDate'] as String? ?? json['createdAt'] as String?,
      version: (json['version'] as num?)?.toInt() ?? 1,
    );
  }

  Map<String, dynamic> toJson() {
    return {
      'id': id,
      'serviceTag': serviceTag,
      'opaqueToken': opaqueToken,
      'assetType': assetType,
      'makeModel': makeModel,
      'serialNumber': serialNumber,
      'department': department,
      'location': location,
      'status': status,
      'specifications': specifications,
      'assignedUser': assignedUser,
      'lastInspectionDate': lastInspectionDate,
      'version': version,
    };
  }
}
