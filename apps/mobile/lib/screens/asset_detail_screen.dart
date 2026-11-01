import 'package:flutter/material.dart';
import '../models/asset_model.dart';
import '../services/api_service.dart';
import 'inspection_form_screen.dart';

class AssetDetailScreen extends StatelessWidget {
  final AssetModel asset;
  final MobileApiService apiService;

  const AssetDetailScreen({
    super.key,
    required this.asset,
    required this.apiService,
  });

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: Text(asset.serviceTag),
        actions: [
          Container(
            margin: const EdgeInsets.only(right: 16),
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
            decoration: BoxDecoration(
              color: asset.status == 'InService' ? const Color(0xFF267451).withAlpha(25) : const Color(0xFFA56713).withAlpha(25),
              borderRadius: BorderRadius.circular(12),
              border: Border.all(
                color: asset.status == 'InService' ? const Color(0xFF267451).withAlpha(60) : const Color(0xFFA56713).withAlpha(60),
              ),
            ),
            child: Text(
              asset.status,
              style: TextStyle(
                color: asset.status == 'InService' ? const Color(0xFF267451) : const Color(0xFFA56713),
                fontSize: 12,
                fontWeight: FontWeight.bold,
              ),
            ),
          ),
        ],
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(16.0),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            // Model Header Card
            Card(
              elevation: 0,
              color: const Color(0xFFEAF1F8), // surface-secondary
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: const BorderSide(color: Color(0xFFD9E3EF)),
              ),
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: Row(
                  children: [
                    Container(
                      padding: const EdgeInsets.all(10),
                      decoration: BoxDecoration(
                        color: const Color(0xFF13548F), // brand-primary
                        borderRadius: BorderRadius.circular(8),
                      ),
                      child: const Icon(Icons.computer, color: Colors.white, size: 24),
                    ),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            asset.makeModel,
                            style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
                          ),
                          const SizedBox(height: 2),
                          Text(
                            'Type: ${asset.assetType} · Serial: ${asset.serialNumber}',
                            style: const TextStyle(fontSize: 11, color: Color(0xFF596A7E)),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            ),

            const SizedBox(height: 16),

            // Location & Custody
            Card(
              elevation: 1,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: const BorderSide(color: Color(0xFFD9E3EF)),
              ),
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text(
                      'Custody & Location',
                      style: TextStyle(fontSize: 13, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
                    ),
                    const Divider(height: 18, color: Color(0xFFD9E3EF)),
                    _buildInfoRow('Department', asset.department),
                    _buildInfoRow('Physical Location', asset.location),
                    _buildInfoRow('Assigned Custodian', asset.assignedUser ?? 'Unassigned (Shared Pool)'),
                    _buildInfoRow('Last Inspected', asset.lastInspectionDate ?? 'No prior record'),
                  ],
                ),
              ),
            ),

            const SizedBox(height: 16),

            // Hardware Specs
            if (asset.specifications.isNotEmpty)
              Card(
                elevation: 1,
                shape: RoundedRectangleBorder(
                  borderRadius: BorderRadius.circular(12),
                  side: const BorderSide(color: Color(0xFFD9E3EF)),
                ),
                child: Padding(
                  padding: const EdgeInsets.all(16.0),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const Text(
                        'Hardware Specifications',
                        style: TextStyle(fontSize: 13, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
                      ),
                      const Divider(height: 18, color: Color(0xFFD9E3EF)),
                      ...asset.specifications.entries.map(
                        (e) => _buildInfoRow(e.key, e.value),
                      ),
                    ],
                  ),
                ),
              ),

            const SizedBox(height: 24),

            // Inspection Action Button
            SizedBox(
              width: double.infinity,
              height: 48,
              child: ElevatedButton.icon(
                icon: const Icon(Icons.checklist_rtl),
                label: const Text('Record Physical Inspection', style: TextStyle(fontSize: 15)),
                style: ElevatedButton.styleFrom(
                  backgroundColor: const Color(0xFF13548F),
                  foregroundColor: Colors.white,
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
                ),
                onPressed: () {
                  Navigator.push(
                    context,
                    MaterialPageRoute(
                      builder: (context) => InspectionFormScreen(
                        asset: asset,
                        apiService: apiService,
                      ),
                    ),
                  );
                },
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildInfoRow(String label, String value) {
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4.0),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          Text(label, style: const TextStyle(fontSize: 12, color: Color(0xFF596A7E))),
          Text(value, style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600, color: Color(0xFF233449))),
        ],
      ),
    );
  }
}
