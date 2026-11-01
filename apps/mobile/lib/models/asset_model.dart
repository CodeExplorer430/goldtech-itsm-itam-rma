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
  });

  factory AssetModel.fromJson(Map<String, dynamic> json) {
    return AssetModel(
      id: json['id'] as String,
      serviceTag: json['serviceTag'] as String,
      opaqueToken: json['opaqueToken'] as String,
      assetType: json['assetType'] as String,
      makeModel: json['makeModel'] as String,
      serialNumber: json['serialNumber'] as String,
      department: json['department'] as String? ?? json['assignedDepartment'] as String? ?? 'General',
      location: json['location'] as String,
      status: json['status'] as String,
      specifications: (json['specifications'] as Map<String, dynamic>?)?.map(
            (k, v) => MapEntry(k, v.toString()),
          ) ??
          {},
      assignedUser: json['assignedUser'] as String? ?? json['assignedToUser'] as String?,
      lastInspectionDate: json['lastInspectionDate'] as String?,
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
    };
  }
}
