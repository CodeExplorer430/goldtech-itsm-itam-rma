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

  String _conditionRating = 'Good';
  bool _powerTestPassed = true;
  bool _cablingIntact = true;
  bool _cleanlinessPassed = true;
  bool _isSubmitting = false;
  String? _submissionError;

  String _idempotencyKey = '';
  String _pendingFingerprint = '';

  @override
  void initState() {
    super.initState();
    _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');
  }

  @override
  void dispose() {
    _observationsController.dispose();
    super.dispose();
  }

  Future<void> _handleSubmit() async {
    if (!_formKey.currentState!.validate()) return;

    setState(() {
      _isSubmitting = true;
      _submissionError = null;
    });

    final submission = InspectionSubmission(
      assetId: widget.asset.id,
      conditionRating: _conditionRating,
      powerTestPassed: _powerTestPassed,
      cablingIntact: _cablingIntact,
      cleanlinessPassed: _cleanlinessPassed,
      observations: _observationsController.text.trim(),
      version: widget.asset.version,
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

      if (!mounted) return;
      _pendingFingerprint = '';
      _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');

      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: const Text('Inspection record committed to backend authority.'),
          backgroundColor: statusColors.success,
        ),
      );

      Navigator.pop(context, updatedAsset);
    } catch (e) {
      if (e is ApiException &&
          e.statusCode >= 400 &&
          e.statusCode < 500 &&
          e.statusCode != 401 &&
          e.statusCode != 408 &&
          e.statusCode != 429) {
        _pendingFingerprint = '';
        _idempotencyKey = MobileApiService.generateIdempotencyKey(prefix: 'insp');
      }
      if (!mounted) return;
      setState(() {
        _submissionError = e.toString();
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Submission failed: $e'),
          backgroundColor: colorScheme.error,
        ),
      );
    } finally {
      if (mounted) {
        setState(() => _isSubmitting = false);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final disableAnimations = MediaQuery.disableAnimationsOf(context);

    final description = (widget.asset.description != null && widget.asset.description!.trim().isNotEmpty)
        ? widget.asset.description!.trim()
        : widget.asset.serviceTag;
    final location = (widget.asset.location != null && widget.asset.location!.trim().isNotEmpty)
        ? widget.asset.location!.trim()
        : 'Location not recorded';

    return Scaffold(
      appBar: AppBar(
        title: Text('Inspection: ${widget.asset.serviceTag}'),
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(16.0),
        child: Form(
          key: _formKey,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              // Target asset header card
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
                    'Location: $location · v${widget.asset.version}',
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
                  child: Row(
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
                ),
              ],

              const SizedBox(height: 18),

              Text(
                'Physical Condition Rating',
                style: theme.textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                  color: colorScheme.onSurface,
                ),
              ),
              const SizedBox(height: 8),

              SegmentedButton<String>(
                segments: const [
                  ButtonSegment(value: 'Good', label: Text('Good', style: TextStyle(fontSize: 12))),
                  ButtonSegment(value: 'Fair', label: Text('Fair', style: TextStyle(fontSize: 12))),
                  ButtonSegment(value: 'Poor', label: Text('Poor', style: TextStyle(fontSize: 12))),
                  ButtonSegment(value: 'NeedsRepair', label: Text('Repair', style: TextStyle(fontSize: 12))),
                ],
                selected: {_conditionRating},
                onSelectionChanged: _isSubmitting
                    ? null
                    : (set) => setState(() => _conditionRating = set.first),
              ),

              const SizedBox(height: 20),

              Text(
                'Inspection Checklist',
                style: theme.textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                  color: colorScheme.onSurface,
                ),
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
                    SwitchListTile(
                      activeThumbColor: colorScheme.primary,
                      title: Text(
                        'Power & Boot Diagnostics',
                        style: theme.textTheme.bodyMedium?.copyWith(color: colorScheme.onSurface),
                      ),
                      subtitle: Text(
                        'Unit powers on without thermal or PSU alerts',
                        style: theme.textTheme.bodySmall?.copyWith(
                          color: colorScheme.onSurfaceVariant,
                        ),
                      ),
                      value: _powerTestPassed,
                      onChanged: _isSubmitting ? null : (val) => setState(() => _powerTestPassed = val),
                    ),
                    Divider(height: 1, color: colorScheme.outline),
                    SwitchListTile(
                      activeThumbColor: colorScheme.primary,
                      title: Text(
                        'Cables, Ports & Peripherals',
                        style: theme.textTheme.bodyMedium?.copyWith(color: colorScheme.onSurface),
                      ),
                      subtitle: Text(
                        'Physical connectors and cables are intact and seated',
                        style: theme.textTheme.bodySmall?.copyWith(
                          color: colorScheme.onSurfaceVariant,
                        ),
                      ),
                      value: _cablingIntact,
                      onChanged: _isSubmitting ? null : (val) => setState(() => _cablingIntact = val),
                    ),
                    Divider(height: 1, color: colorScheme.outline),
                    SwitchListTile(
                      activeThumbColor: colorScheme.primary,
                      title: Text(
                        'Ventilation & Cleanliness',
                        style: theme.textTheme.bodyMedium?.copyWith(color: colorScheme.onSurface),
                      ),
                      subtitle: Text(
                        'No excessive dust buildup or blocked air vents',
                        style: theme.textTheme.bodySmall?.copyWith(
                          color: colorScheme.onSurfaceVariant,
                        ),
                      ),
                      value: _cleanlinessPassed,
                      onChanged: _isSubmitting ? null : (val) => setState(() => _cleanlinessPassed = val),
                    ),
                  ],
                ),
              ),

              const SizedBox(height: 18),

              Text(
                'Technician Field Observations',
                style: theme.textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                  color: colorScheme.onSurface,
                ),
              ),
              const SizedBox(height: 6),

              TextFormField(
                controller: _observationsController,
                enabled: !_isSubmitting,
                maxLines: 4,
                maxLength: 4000,
                style: TextStyle(color: colorScheme.onSurface),
                decoration: InputDecoration(
                  hintText: 'Record physical wear, environment conditions, or recommendations...',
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
                    _submissionError != null ? 'Retry Inspection Submission' : 'Submit Inspection Report',
                    style: const TextStyle(fontSize: 14),
                  ),
                  style: ElevatedButton.styleFrom(
                    backgroundColor: colorScheme.primary,
                    foregroundColor: colorScheme.onPrimary,
                    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
                  ),
                  onPressed: _isSubmitting ? null : _handleSubmit,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
