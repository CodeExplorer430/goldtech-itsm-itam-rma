import 'package:flutter/material.dart';
import '../main.dart';
import '../models/asset_model.dart';
import '../models/inspection_model.dart';
import '../services/api_service.dart';

class InspectionFormScreen extends StatefulWidget {
  final AssetModel asset;
  final MobileApiService apiService;

  const InspectionFormScreen({
    super.key,
    required this.asset,
    required this.apiService,
  });

  @override
  State<InspectionFormScreen> createState() => _InspectionFormScreenState();
}

class _InspectionFormScreenState extends State<InspectionFormScreen> {
  final _formKey = GlobalKey<FormState>();
  final TextEditingController _observationsController = TextEditingController();

  late AssetModel _asset;
  String? _conditionRating;
  String? _conditionError;
  bool? _powerTestPassed;
  bool? _cablingIntact;
  bool? _cleanlinessPassed;
  bool _isSubmitting = false;
  bool _isReloadingAsset = false;
  bool _isStaleVersion = false;
  String? _submissionError;

  String _idempotencyKey = '';
  String _pendingFingerprint = '';

  bool _isSameActiveSession(int sessionEpoch) =>
      widget.apiService.isAuthenticated &&
      widget.apiService.sessionEpoch == sessionEpoch;

  @override
  void initState() {
    super.initState();
    _asset = widget.asset;
    _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');
  }

  @override
  void dispose() {
    _observationsController.dispose();
    super.dispose();
  }

  Future<void> _handleRefreshAsset() async {
    if (_isReloadingAsset || _isSubmitting) return;
    if (!widget.apiService.isAuthenticated) return;

    final sessionEpoch = widget.apiService.sessionEpoch;
    setState(() => _isReloadingAsset = true);

    final statusColors = FieldStatusColors.of(context);
    final colorScheme = Theme.of(context).colorScheme;

    try {
      final latest = await widget.apiService.getAssetById(_asset.id);
      if (!mounted || !_isSameActiveSession(sessionEpoch)) return;
      setState(() {
        _asset = latest;
        _isStaleVersion = false;
        _submissionError = null;
        _pendingFingerprint = '';
        _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Equipment updated to v${latest.version}. Your notes were kept.'),
          backgroundColor: statusColors.success,
        ),
      );
    } catch (e) {
      if (!mounted || !_isSameActiveSession(sessionEpoch)) return;
      setState(() => _submissionError = 'Could not refresh equipment: $e');
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Refresh failed: $e'),
          backgroundColor: colorScheme.error,
        ),
      );
    } finally {
      if (mounted) setState(() => _isReloadingAsset = false);
    }
  }

  Future<void> _handleSubmit() async {
    if (_isSubmitting || _isReloadingAsset) return;

    final formValid = _formKey.currentState!.validate();
    final selectedCondition = _conditionRating;
    if (selectedCondition == null) {
      setState(() => _conditionError = 'Please select the observed equipment condition.');
    } else if (_conditionError != null) {
      setState(() => _conditionError = null);
    }
    if (!formValid || selectedCondition == null) return;
    if (!widget.apiService.isAuthenticated) return;

    final sessionEpoch = widget.apiService.sessionEpoch;
    setState(() {
      _isSubmitting = true;
      _submissionError = null;
      _isStaleVersion = false;
    });

    final submission = InspectionSubmission(
      assetId: _asset.id,
      conditionRating: selectedCondition,
      powerTestPassed: _powerTestPassed,
      cablingIntact: _cablingIntact,
      cleanlinessPassed: _cleanlinessPassed,
      observations: _observationsController.text.trim(),
      version: _asset.version,
    );

    final apiBody = submission.toApiJson();
    final fingerprint =
        '${submission.assetId}::${submission.version}::${apiBody['conditionObserved']}::${apiBody['observation']}';
    if (_pendingFingerprint.isNotEmpty && _pendingFingerprint != fingerprint) {
      _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');
    }
    _pendingFingerprint = fingerprint;

    final statusColors = FieldStatusColors.of(context);
    final colorScheme = Theme.of(context).colorScheme;

    try {
      final updatedAsset = await widget.apiService.submitInspection(
        submission,
        idempotencyKey: _idempotencyKey,
      );

      if (!mounted || !_isSameActiveSession(sessionEpoch)) return;
      _pendingFingerprint = '';
      _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');

      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: const Text('On-site check saved.'),
          backgroundColor: statusColors.success,
        ),
      );

      Navigator.pop(context, updatedAsset ?? _asset);
    } catch (e) {
      if (!mounted || !_isSameActiveSession(sessionEpoch)) return;
      final isStale = e is ApiException && (e.statusCode == 412 || e.code == 'stale_version');
      if (e is ApiException &&
          e.statusCode >= 400 &&
          e.statusCode < 500 &&
          e.statusCode != 401 &&
          e.statusCode != 408 &&
          e.statusCode != 429) {
        _pendingFingerprint = '';
        _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');
      }
      setState(() {
        _isStaleVersion = isStale;
        _submissionError = isStale
            ? 'This equipment record was updated elsewhere (form is on v${_asset.version}). Refresh equipment to load the latest version without losing your notes.'
            : e.toString();
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            isStale
                ? 'Equipment version is outdated. Refresh equipment to save.'
                : 'Submission failed: $e',
          ),
          backgroundColor: colorScheme.error,
        ),
      );
    } finally {
      if (mounted) setState(() => _isSubmitting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final disableAnimations = MediaQuery.disableAnimationsOf(context);
    final isBusy = _isSubmitting || _isReloadingAsset;

    final description = (_asset.description != null && _asset.description!.trim().isNotEmpty)
        ? _asset.description!.trim()
        : _asset.serviceTag;
    final location = (_asset.location != null && _asset.location!.trim().isNotEmpty)
        ? _asset.location!.trim()
        : 'Location not recorded';

    final sectionTitleStyle = theme.textTheme.titleSmall?.copyWith(
      fontWeight: FontWeight.bold,
      color: colorScheme.onSurface,
    );

    return Scaffold(
      appBar: AppBar(title: Text('On-site Check: ${_asset.serviceTag}')),
      body: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(16.0, 16.0, 16.0, 80.0),
        child: Form(
          key: _formKey,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              // Target equipment header card
              Card(
                color: colorScheme.surfaceContainerHighest,
                elevation: 0,
                shape: RoundedRectangleBorder(
                  borderRadius: BorderRadius.circular(12),
                  side: BorderSide(color: colorScheme.outline),
                ),
                child: ListTile(
                  leading: Icon(Icons.verified_outlined, color: colorScheme.primary),
                  title: Text(
                    description,
                    style: theme.textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                      color: colorScheme.onSurface,
                    ),
                  ),
                  subtitle: Text(
                    'Location: $location · v${_asset.version}',
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: colorScheme.onSurfaceVariant,
                    ),
                  ),
                ),
              ),

              if (_submissionError != null) ...[
                const SizedBox(height: 12),
                AnimatedContainer(
                  duration: disableAnimations ? Duration.zero : const Duration(milliseconds: 160),
                  padding: const EdgeInsets.all(12),
                  decoration: BoxDecoration(
                    color: colorScheme.errorContainer,
                    borderRadius: BorderRadius.circular(8),
                    border: Border.all(color: colorScheme.error.withAlpha(120)),
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Icon(Icons.error_outline, size: 18, color: colorScheme.onErrorContainer),
                          const SizedBox(width: 8),
                          Expanded(
                            child: Text(
                              _submissionError!,
                              style: theme.textTheme.bodySmall?.copyWith(
                                color: colorScheme.onErrorContainer,
                              ),
                            ),
                          ),
                        ],
                      ),
                      if (_isStaleVersion) ...[
                        const SizedBox(height: 10),
                        OutlinedButton.icon(
                          style: OutlinedButton.styleFrom(
                            foregroundColor: colorScheme.onErrorContainer,
                            side: BorderSide(color: colorScheme.onErrorContainer.withAlpha(140)),
                            minimumSize: const Size(0, 44),
                          ),
                          onPressed: isBusy ? null : _handleRefreshAsset,
                          icon: _isReloadingAsset
                              ? SizedBox(
                                  width: 16,
                                  height: 16,
                                  child: CircularProgressIndicator(
                                    strokeWidth: 2,
                                    color: colorScheme.onErrorContainer,
                                  ),
                                )
                              : const Icon(Icons.refresh, size: 16),
                          label: Text(_isReloadingAsset ? 'Refreshing...' : 'Refresh equipment'),
                        ),
                      ],
                    ],
                  ),
                ),
              ],

              const SizedBox(height: 18),

              Text('Equipment Condition', style: sectionTitleStyle),
              const SizedBox(height: 8),

              SegmentedButton<String>(
                key: const Key('condition-selector'),
                emptySelectionAllowed: true,
                segments: const [
                  ButtonSegment(value: 'Good', label: Text('Good', style: TextStyle(fontSize: 12))),
                  ButtonSegment(value: 'Fair', label: Text('Fair', style: TextStyle(fontSize: 12))),
                  ButtonSegment(value: 'Poor', label: Text('Poor', style: TextStyle(fontSize: 12))),
                  ButtonSegment(value: 'NeedsRepair', label: Text('Repair', style: TextStyle(fontSize: 12))),
                ],
                selected: _conditionRating == null ? const <String>{} : {_conditionRating!},
                onSelectionChanged: isBusy
                    ? null
                    : (set) => setState(() {
                        _conditionRating = set.isEmpty ? null : set.first;
                        if (_conditionRating != null) _conditionError = null;
                      }),
              ),
              if (_conditionError != null) ...[
                const SizedBox(height: 6),
                Text(
                  _conditionError!,
                  key: const Key('condition-error'),
                  style: theme.textTheme.bodySmall?.copyWith(color: colorScheme.error),
                ),
              ],

              const SizedBox(height: 20),

              Text('On-site Checklist', style: sectionTitleStyle),
              const SizedBox(height: 4),
              Text(
                'Mark only the items you actually checked. Unchecked items stay blank.',
                style: theme.textTheme.bodySmall?.copyWith(color: colorScheme.onSurfaceVariant),
              ),
              const SizedBox(height: 8),

              Card(
                elevation: 0,
                shape: RoundedRectangleBorder(
                  borderRadius: BorderRadius.circular(12),
                  side: BorderSide(color: colorScheme.outline),
                ),
                child: Column(
                  children: [
                    _buildChecklistItem(
                      itemKey: const Key('checklist-power'),
                      title: 'Power and startup',
                      subtitle: 'Powers on cleanly without power or startup errors',
                      value: _powerTestPassed,
                      onChanged: isBusy ? null : (val) => setState(() => _powerTestPassed = val),
                    ),
                    Divider(height: 1, color: colorScheme.outline),
                    _buildChecklistItem(
                      itemKey: const Key('checklist-cabling'),
                      title: 'Cables, ports, and peripherals',
                      subtitle: 'Physical connectors, ports, and cables are intact and seated',
                      value: _cablingIntact,
                      onChanged: isBusy ? null : (val) => setState(() => _cablingIntact = val),
                    ),
                    Divider(height: 1, color: colorScheme.outline),
                    _buildChecklistItem(
                      itemKey: const Key('checklist-cleanliness'),
                      title: 'Cooling and cleanliness',
                      subtitle: 'Vents, fans, and enclosure are clear of dust or obstruction',
                      value: _cleanlinessPassed,
                      onChanged: isBusy ? null : (val) => setState(() => _cleanlinessPassed = val),
                    ),
                  ],
                ),
              ),

              const SizedBox(height: 18),

              Text('Field Observations', style: sectionTitleStyle),
              const SizedBox(height: 6),

              TextFormField(
                controller: _observationsController,
                enabled: !isBusy,
                maxLines: 4,
                maxLength: 4000,
                style: TextStyle(color: colorScheme.onSurface),
                decoration: InputDecoration(
                  hintText: 'Record physical wear, environment conditions, or follow-up notes...',
                  hintStyle: TextStyle(fontSize: 12, color: colorScheme.onSurfaceVariant),
                  border: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(8),
                    borderSide: BorderSide(color: colorScheme.outline),
                  ),
                  enabledBorder: OutlineInputBorder(
                    borderRadius: BorderRadius.circular(8),
                    borderSide: BorderSide(color: colorScheme.outline),
                  ),
                  filled: true,
                  fillColor: colorScheme.surface,
                ),
                validator: (value) {
                  if (value == null || value.trim().isEmpty) {
                    return 'Observation is required (1–4000 characters).';
                  }
                  return null;
                },
              ),

              const SizedBox(height: 20),

              SizedBox(
                width: double.infinity,
                height: 48,
                child: ElevatedButton.icon(
                  icon: _isSubmitting
                      ? SizedBox(
                          width: 18,
                          height: 18,
                          child: CircularProgressIndicator(
                            color: colorScheme.onPrimary,
                            strokeWidth: 2,
                          ),
                        )
                      : const Icon(Icons.send),
                  label: Text(
                    (_submissionError != null && !_isStaleVersion)
                        ? 'Retry On-site Check'
                        : 'Save On-site Check',
                    style: const TextStyle(fontSize: 14),
                  ),
                  style: ElevatedButton.styleFrom(
                    backgroundColor: colorScheme.primary,
                    foregroundColor: colorScheme.onPrimary,
                    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
                  ),
                  onPressed: (isBusy || _isStaleVersion) ? null : _handleSubmit,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildChecklistItem({
    required Key itemKey,
    required String title,
    required String subtitle,
    required bool? value,
    required ValueChanged<bool?>? onChanged,
  }) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final statusColors = FieldStatusColors.of(context);
    return Padding(
      key: itemKey,
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(title, style: theme.textTheme.bodyMedium?.copyWith(fontWeight: FontWeight.w600, color: colorScheme.onSurface)),
          const SizedBox(height: 2),
          Text(subtitle, style: theme.textTheme.bodySmall?.copyWith(color: colorScheme.onSurfaceVariant)),
          const SizedBox(height: 8),
          Wrap(
            spacing: 8,
            runSpacing: 6,
            children: [
              ChoiceChip(
                label: const Text('Not checked'),
                selected: value == null,
                onSelected: onChanged == null ? null : (_) => onChanged(null),
              ),
              ChoiceChip(
                label: const Text('Pass'),
                selected: value == true,
                selectedColor: statusColors.success.withAlpha(40),
                onSelected: onChanged == null ? null : (_) => onChanged(true),
              ),
              ChoiceChip(
                label: const Text('Issue found'),
                selected: value == false,
                selectedColor: statusColors.danger.withAlpha(40),
                onSelected: onChanged == null ? null : (_) => onChanged(false),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
