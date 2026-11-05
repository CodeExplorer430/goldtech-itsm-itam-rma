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
      version: widget.asset.version,
    );

    try {
      await widget.apiService.submitInspection(submission);

      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text('Inspection record committed to backend authority.'),
          backgroundColor: Color(0xFF267451),
        ),
      );

      Navigator.pop(context);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Submission failed: $e'),
          backgroundColor: const Color(0xFFB63C45),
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
            // Target asset header card
            Card(
              color: const Color(0xFFEAF1F8),
              elevation: 0,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(10),
                side: const BorderSide(color: Color(0xFFD9E3EF)),
              ),
              child: ListTile(
                leading: const Icon(Icons.verified_outlined, color: Color(0xFF13548F)),
                title: Text(widget.asset.makeModel, style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 13, color: Color(0xFF233449))),
                subtitle: Text('Location: ${widget.asset.location}', style: const TextStyle(fontSize: 11, color: Color(0xFF596A7E))),
              ),
            ),

            const SizedBox(height: 18),

            const Text(
              'Physical Condition Rating',
              style: TextStyle(fontSize: 13, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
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
              onSelectionChanged: (set) => setState(() => _conditionRating = set.first),
            ),

            const SizedBox(height: 20),

            const Text(
              'Inspection Checklist',
              style: TextStyle(fontSize: 13, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
            ),
            const SizedBox(height: 8),

            Card(
              elevation: 1,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: const BorderSide(color: Color(0xFFD9E3EF)),
              ),
              child: Column(
                children: [
                  SwitchListTile(
                    activeThumbColor: const Color(0xFF13548F),
                    title: const Text('Power & Boot Diagnostics', style: TextStyle(fontSize: 13)),
                    subtitle: const Text('Unit powers on without thermal or PSU alerts', style: TextStyle(fontSize: 11, color: Color(0xFF596A7E))),
                    value: _powerTestPassed,
                    onChanged: (val) => setState(() => _powerTestPassed = val),
                  ),
                  const Divider(height: 1, color: Color(0xFFD9E3EF)),
                  SwitchListTile(
                    activeThumbColor: const Color(0xFF13548F),
                    title: const Text('Cables, Ports & Peripherals', style: TextStyle(fontSize: 13)),
                    subtitle: const Text('Physical connectors and cables are intact and seated', style: TextStyle(fontSize: 11, color: Color(0xFF596A7E))),
                    value: _cablingIntact,
                    onChanged: (val) => setState(() => _cablingIntact = val),
                  ),
                  const Divider(height: 1, color: Color(0xFFD9E3EF)),
                  SwitchListTile(
                    activeThumbColor: const Color(0xFF13548F),
                    title: const Text('Ventilation & Cleanliness', style: TextStyle(fontSize: 13)),
                    subtitle: const Text('No excessive dust buildup or blocked air vents', style: TextStyle(fontSize: 11, color: Color(0xFF596A7E))),
                    value: _cleanlinessPassed,
                    onChanged: (val) => setState(() => _cleanlinessPassed = val),
                  ),
                ],
              ),
            ),

            const SizedBox(height: 18),

            const Text(
              'Technician Field Observations',
              style: TextStyle(fontSize: 13, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
            ),
            const SizedBox(height: 6),

            TextField(
              controller: _observationsController,
              maxLines: 4,
              decoration: InputDecoration(
                hintText: 'Record physical wear, environment conditions, or recommendations...',
                hintStyle: const TextStyle(fontSize: 12, color: Color(0xFF596A7E)),
                border: OutlineInputBorder(
                  borderRadius: BorderRadius.circular(8),
                  borderSide: const BorderSide(color: Color(0xFFD9E3EF)),
                ),
                filled: true,
                fillColor: Colors.white,
              ),
            ),

            const SizedBox(height: 20),

            SizedBox(
              width: double.infinity,
              height: 48,
              child: ElevatedButton.icon(
                icon: _isSubmitting
                    ? const SizedBox(
                        width: 18,
                        height: 18,
                        child: CircularProgressIndicator(color: Colors.white, strokeWidth: 2),
                      )
                    : const Icon(Icons.send),
                label: const Text('Submit Inspection Report', style: TextStyle(fontSize: 14)),
                style: ElevatedButton.styleFrom(
                  backgroundColor: const Color(0xFF13548F),
                  foregroundColor: Colors.white,
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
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
