import 'package:flutter/material.dart';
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
  String _conditionRating = 'Good';
  bool _powerTestPassed = true;
  bool _cablingIntact = true;
  bool _cleanlinessPassed = true;
  final TextEditingController _observationsController = TextEditingController();
  bool _isSubmitting = false;

  @override
  void dispose() {
    _observationsController.dispose();
    super.dispose();
  }

  Future<void> _handleSubmit() async {
    setState(() => _isSubmitting = true);

    final submission = InspectionSubmission(
      assetId: widget.asset.id,
      conditionRating: _conditionRating,
      powerTestPassed: _powerTestPassed,
      cablingIntact: _cablingIntact,
      cleanlinessPassed: _cleanlinessPassed,
      observations: _observationsController.text.trim().isEmpty
          ? 'Standard routine inspection completed.'
          : _observationsController.text.trim(),
    );

    try {
      await widget.apiService.submitInspection(submission);

      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text('Inspection record submitted to server authority.'),
          backgroundColor: Colors.green,
        ),
      );

      // Pop back to task list or asset detail
      Navigator.pop(context);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Submission failed: $e'),
          backgroundColor: Colors.red,
        ),
      );
    } finally {
      if (mounted) setState(() => _isSubmitting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: Text('Inspection: ${widget.asset.serviceTag}'),
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(16.0),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            // Target header
            Card(
              color: Colors.grey.shade50,
              elevation: 0,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: Colors.grey.shade300),
              ),
              child: ListTile(
                leading: const Icon(Icons.verified_outlined, color: Colors.indigo),
                title: Text(widget.asset.makeModel, style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 14)),
                subtitle: Text('Location: ${widget.asset.location}', style: const TextStyle(fontSize: 12)),
              ),
            ),

            const SizedBox(height: 20),

            const Text(
              'Physical Condition Rating',
              style: TextStyle(fontSize: 14, fontWeight: FontWeight.bold),
            ),
            const SizedBox(height: 8),

            SegmentedButton<String>(
              segments: const [
                ButtonSegment(value: 'Good', label: Text('Good')),
                ButtonSegment(value: 'Fair', label: Text('Fair')),
                ButtonSegment(value: 'Poor', label: Text('Poor')),
                ButtonSegment(value: 'NeedsRepair', label: Text('Repair')),
              ],
              selected: {_conditionRating},
              onSelectionChanged: (set) => setState(() => _conditionRating = set.first),
            ),

            const SizedBox(height: 24),

            const Text(
              'Inspection Checklist',
              style: TextStyle(fontSize: 14, fontWeight: FontWeight.bold),
            ),
            const SizedBox(height: 8),

            Card(
              elevation: 1,
              shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(16)),
              child: Column(
                children: [
                  SwitchListTile(
                    title: const Text('Power & Boot Diagnostics', style: TextStyle(fontSize: 14)),
                    subtitle: const Text('Unit powers on without thermal or PSU alerts', style: TextStyle(fontSize: 12)),
                    value: _powerTestPassed,
                    onChanged: (val) => setState(() => _powerTestPassed = val),
                  ),
                  const Divider(height: 1),
                  SwitchListTile(
                    title: const Text('Cables, Ports & Peripherals', style: TextStyle(fontSize: 14)),
                    subtitle: const Text('Physical connectors and cables are intact and seated', style: TextStyle(fontSize: 12)),
                    value: _cablingIntact,
                    onChanged: (val) => setState(() => _cablingIntact = val),
                  ),
                  const Divider(height: 1),
                  SwitchListTile(
                    title: const Text('Ventilation & Cleanliness', style: TextStyle(fontSize: 14)),
                    subtitle: const Text('No excessive dust buildup or blocked air vents', style: TextStyle(fontSize: 12)),
                    value: _cleanlinessPassed,
                    onChanged: (val) => setState(() => _cleanlinessPassed = val),
                  ),
                ],
              ),
            ),

            const SizedBox(height: 20),

            const Text(
              'Technician Field Observations',
              style: TextStyle(fontSize: 14, fontWeight: FontWeight.bold),
            ),
            const SizedBox(height: 8),

            TextField(
              controller: _observationsController,
              maxLines: 4,
              decoration: InputDecoration(
                hintText: 'Record physical wear, environment conditions, or recommendations...',
                border: OutlineInputBorder(borderRadius: BorderRadius.circular(12)),
                filled: true,
                fillColor: Colors.white,
              ),
            ),

            const SizedBox(height: 24),

            SizedBox(
              width: double.infinity,
              height: 50,
              child: ElevatedButton.icon(
                icon: _isSubmitting
                    ? const SizedBox(
                        width: 20,
                        height: 20,
                        child: CircularProgressIndicator(color: Colors.white, strokeWidth: 2),
                      )
                    : const Icon(Icons.send),
                label: const Text('Submit Inspection Report', style: TextStyle(fontSize: 16)),
                style: ElevatedButton.styleFrom(
                  backgroundColor: Colors.indigo.shade900,
                  foregroundColor: Colors.white,
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
                ),
                onPressed: _isSubmitting ? null : _handleSubmit,
              ),
            ),
          ],
        ),
      ),
    );
  }
}
