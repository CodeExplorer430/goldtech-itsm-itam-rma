class InspectionSubmission {
  final String assetId;
  final String conditionRating; // 'Good', 'Fair', 'Poor', 'NeedsRepair'
  final bool powerTestPassed;
  final bool cablingIntact;
  final bool cleanlinessPassed;
  final String observations;

  const InspectionSubmission({
    required this.assetId,
    required this.conditionRating,
    required this.powerTestPassed,
    required this.cablingIntact,
    required this.cleanlinessPassed,
    required this.observations,
  });

  Map<String, dynamic> toJson() {
    return {
      'assetId': assetId,
      'conditionRating': conditionRating,
      'powerTestPassed': powerTestPassed,
      'cablingIntact': cablingIntact,
      'cleanlinessPassed': cleanlinessPassed,
      'observations': observations,
      'timestamp': DateTime.now().toUtc().toIso8601String(),
    };
  }
}
