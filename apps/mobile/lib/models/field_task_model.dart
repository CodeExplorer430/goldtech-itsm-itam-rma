class FieldTaskModel {
  final String id;
  final String taskNumber;
  final String title;
  final String location;
  final String priority;
  final String status;
  final String? relatedServiceTag;
  final DateTime scheduledDate;

  const FieldTaskModel({
    required this.id,
    required this.taskNumber,
    required this.title,
    required this.location,
    required this.priority,
    required this.status,
    this.relatedServiceTag,
    required this.scheduledDate,
  });

  factory FieldTaskModel.fromJson(Map<String, dynamic> json) {
    return FieldTaskModel(
      id: json['id'] as String,
      taskNumber: json['taskNumber'] as String,
      title: json['title'] as String,
      location: json['location'] as String,
      priority: json['priority'] as String,
      status: json['status'] as String,
      relatedServiceTag: json['relatedServiceTag'] as String?,
      scheduledDate: DateTime.parse(json['scheduledDate'] as String),
    );
  }
}
