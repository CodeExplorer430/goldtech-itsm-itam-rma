class InspectionSubmission {
  final String assetId;
  final String conditionRating; // 'Good', 'Fair', 'Poor', 'NeedsRepair'
  final bool powerTestPassed;
  final bool cablingIntact;
  final bool cleanlinessPassed;
  final String observations;
  final int version;

  const InspectionSubmission({
    required this.assetId,
    required this.conditionRating,
    required this.powerTestPassed,
    required this.cablingIntact,
    required this.cleanlinessPassed,
    required this.observations,
    this.version = 1,
  });

  Map<String, dynamic> toJson() {
    return {
      'assetId': assetId,
      'conditionRating': conditionRating,
      'powerTestPassed': powerTestPassed,
      'cablingIntact': cablingIntact,
      'cleanlinessPassed': cleanlinessPassed,
      'observations': observations,
      'version': version,
      'timestamp': DateTime.now().toUtc().toIso8601String(),
    };
  }

  /// OpenAPI schema: { "observation": string, "conditionObserved": string }
  Map<String, dynamic> toApiJson() {
    return {
      'observation': observations.isNotEmpty ? observations : 'Routine field inspection completed.',
      'conditionObserved': conditionRating,
    };
  }
}
