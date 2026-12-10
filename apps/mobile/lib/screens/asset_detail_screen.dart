import 'package:flutter/material.dart';
import '../main.dart';
import '../models/asset_model.dart';
import '../models/inspection_model.dart';
import '../services/api_service.dart';
import '../widgets/field_transitions.dart';
import 'inspection_form_screen.dart';

class AssetDetailScreen extends StatefulWidget {
  final AssetModel asset;
  final MobileApiService apiService;

  const AssetDetailScreen({
    super.key,
    required this.asset,
    required this.apiService,
  });

  @override
  State<AssetDetailScreen> createState() => _AssetDetailScreenState();
}

class _AssetDetailScreenState extends State<AssetDetailScreen> {
  late AssetModel _asset;
  late Future<List<AssetInspection>> _inspectionsFuture;

  @override
  void initState() {
    super.initState();
    _asset = widget.asset;
    _inspectionsFuture = widget.apiService.getAssetInspections(_asset.id);
  }

  void _reloadInspections() {
    setState(() {
      _inspectionsFuture = widget.apiService.getAssetInspections(_asset.id);
    });
  }

  Future<void> _openInspectionForm() async {
    final updatedAsset = await Navigator.push<AssetModel>(
      context,
      FieldPageRoute(
        builder: (context) => InspectionFormScreen(
          asset: _asset,
          apiService: widget.apiService,
        ),
      ),
    );

    if (!mounted) return;
    if (updatedAsset != null) {
      setState(() {
        _asset = updatedAsset;
        _inspectionsFuture = widget.apiService.getAssetInspections(_asset.id);
      });
    }
  }

  String _formatTimestamp(DateTime? dt) {
    if (dt == null) return 'Not recorded';
    final utc = dt.toUtc();
    String two(int n) => n.toString().padLeft(2, '0');
    return '${utc.year}-${two(utc.month)}-${two(utc.day)} ${two(utc.hour)}:${two(utc.minute)} UTC';
  }

  String _displayValue(String? raw, {String fallback = 'Not recorded'}) {
    if (raw == null || raw.trim().isEmpty) return fallback;
    return raw.trim();
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final statusColors = FieldStatusColors.of(context);

    final conditionLabel = _displayValue(_asset.condition, fallback: 'Condition Not Recorded');
    final (condColor, condIcon) = statusColors.styleForCondition(_asset.condition, colorScheme);

    return Scaffold(
      appBar: AppBar(
        title: Text(_asset.serviceTag),
        actions: [
          Container(
            margin: const EdgeInsets.only(right: 16),
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
            decoration: BoxDecoration(
              color: condColor.withAlpha(24),
              borderRadius: BorderRadius.circular(999),
              border: Border.all(color: condColor.withAlpha(70)),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(condIcon, size: 13, color: condColor),
                const SizedBox(width: 4),
                Text(
                  conditionLabel,
                  style: TextStyle(
                    color: condColor,
                    fontSize: 12,
                    fontWeight: FontWeight.bold,
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(16.0),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            // Asset Summary Header Card
            Card(
              elevation: 0,
              color: colorScheme.surfaceContainerHighest,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: colorScheme.outline),
              ),
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: Row(
                  children: [
                    Container(
                      padding: const EdgeInsets.all(10),
                      decoration: BoxDecoration(
                        color: colorScheme.primary,
                        borderRadius: BorderRadius.circular(8),
                      ),
                      child: Icon(Icons.computer, color: colorScheme.onPrimary, size: 24),
                    ),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            _displayValue(_asset.description, fallback: 'No description recorded'),
                            style: theme.textTheme.titleMedium?.copyWith(
                              fontWeight: FontWeight.bold,
                              color: colorScheme.onSurface,
                            ),
                          ),
                          const SizedBox(height: 2),
                          Text(
                            'Tag: ${_asset.serviceTag} · Version v${_asset.version}',
                            style: theme.textTheme.bodySmall?.copyWith(
                              color: colorScheme.onSurfaceVariant,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            ),

            const SizedBox(height: 16),

            // Custody, Assignment & Location
            Card(
              elevation: 0,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: colorScheme.outline),
              ),
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Custody & Assignment',
                      style: theme.textTheme.titleSmall?.copyWith(
                        fontWeight: FontWeight.bold,
                        color: colorScheme.onSurface,
                      ),
                    ),
                    Divider(height: 18, color: colorScheme.outline),
                    _buildInfoRow(context, 'Condition', conditionLabel),
                    _buildInfoRow(context, 'Location', _displayValue(_asset.location)),
                    _buildInfoRow(
                      context,
                      'Custodian ID',
                      _displayValue(_asset.custodianId, fallback: 'Unassigned'),
                    ),
                    _buildInfoRow(
                      context,
                      'Technician ID',
                      _displayValue(_asset.technicianId, fallback: 'Unassigned'),
                    ),
                    _buildInfoRow(context, 'Record Version', 'v${_asset.version}'),
                    _buildInfoRow(context, 'Registered', _formatTimestamp(_asset.createdAt)),
                  ],
                ),
              ),
            ),

            const SizedBox(height: 16),

            // Specifications
            Card(
              elevation: 0,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: colorScheme.outline),
              ),
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Hardware Specifications',
                      style: theme.textTheme.titleSmall?.copyWith(
                        fontWeight: FontWeight.bold,
                        color: colorScheme.onSurface,
                      ),
                    ),
                    Divider(height: 18, color: colorScheme.outline),
                    Text(
                      _displayValue(_asset.specifications, fallback: 'No specifications recorded'),
                      style: theme.textTheme.bodyMedium?.copyWith(
                        color: (_asset.specifications?.trim().isNotEmpty ?? false)
                            ? colorScheme.onSurface
                            : colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ],
                ),
              ),
            ),

            const SizedBox(height: 16),

            // Inspection Action Button (48dp target)
            SizedBox(
              width: double.infinity,
              height: 48,
              child: ElevatedButton.icon(
                icon: const Icon(Icons.checklist_rtl),
                label: const Text('Record Physical Inspection', style: TextStyle(fontSize: 15)),
                style: ElevatedButton.styleFrom(
                  backgroundColor: colorScheme.primary,
                  foregroundColor: colorScheme.onPrimary,
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
                ),
                onPressed: _openInspectionForm,
              ),
            ),

            const SizedBox(height: 20),

            // Real Inspection History Section
            Card(
              elevation: 0,
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: colorScheme.outline),
              ),
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Text(
                          'Inspection History',
                          style: theme.textTheme.titleSmall?.copyWith(
                            fontWeight: FontWeight.bold,
                            color: colorScheme.onSurface,
                          ),
                        ),
                        IconButton(
                          icon: const Icon(Icons.refresh, size: 18),
                          tooltip: 'Refresh Inspection History',
                          onPressed: _reloadInspections,
                        ),
                      ],
                    ),
                    Divider(height: 14, color: colorScheme.outline),
                    FutureBuilder<List<AssetInspection>>(
                      future: _inspectionsFuture,
                      builder: (context, snapshot) {
                        if (snapshot.connectionState == ConnectionState.waiting) {
                          return Padding(
                            padding: const EdgeInsets.symmetric(vertical: 16.0),
                            child: Center(
                              child: CircularProgressIndicator(
                                strokeWidth: 2,
                                color: colorScheme.primary,
                              ),
                            ),
                          );
                        }

                        if (snapshot.hasError) {
                          return Padding(
                            padding: const EdgeInsets.symmetric(vertical: 8.0),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  'Unable to load inspection history: ${snapshot.error}',
                                  style: theme.textTheme.bodySmall?.copyWith(
                                    color: colorScheme.error,
                                  ),
                                ),
                                const SizedBox(height: 8),
                                OutlinedButton.icon(
                                  onPressed: _reloadInspections,
                                  icon: const Icon(Icons.refresh, size: 16),
                                  label: const Text('Retry'),
                                ),
                              ],
                            ),
                          );
                        }

                        final inspections = snapshot.data ?? [];
                        if (inspections.isEmpty) {
                          return Padding(
                            padding: const EdgeInsets.symmetric(vertical: 8.0),
                            child: Text(
                              'No physical inspections recorded for this asset yet.',
                              style: theme.textTheme.bodySmall?.copyWith(
                                color: colorScheme.onSurfaceVariant,
                              ),
                            ),
                          );
                        }

                        return ListView.separated(
                          shrinkWrap: true,
                          physics: const NeverScrollableScrollPhysics(),
                          itemCount: inspections.length,
                          separatorBuilder: (_, _) => Divider(height: 16, color: colorScheme.outline),
                          itemBuilder: (context, index) {
                            final item = inspections[index];
                            final (itemColor, itemIcon) =
                                statusColors.styleForCondition(item.conditionObserved, colorScheme);
                            return Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Row(
                                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                                  children: [
                                    Row(
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        Icon(itemIcon, size: 14, color: itemColor),
                                        const SizedBox(width: 4),
                                        Text(
                                          item.conditionObserved,
                                          style: TextStyle(
                                            fontSize: 12,
                                            fontWeight: FontWeight.bold,
                                            color: itemColor,
                                          ),
                                        ),
                                      ],
                                    ),
                                    Text(
                                      _formatTimestamp(item.at),
                                      style: theme.textTheme.labelSmall?.copyWith(
                                        color: colorScheme.onSurfaceVariant,
                                      ),
                                    ),
                                  ],
                                ),
                                const SizedBox(height: 4),
                                Text(
                                  item.observation,
                                  style: theme.textTheme.bodySmall?.copyWith(
                                    color: colorScheme.onSurface,
                                  ),
                                ),
                                const SizedBox(height: 2),
                                Text(
                                  'Inspector: ${item.actorId}',
                                  style: theme.textTheme.labelSmall?.copyWith(
                                    color: colorScheme.onSurfaceVariant,
                                    fontFamily: 'monospace',
                                  ),
                                ),
                              ],
                            );
                          },
                        );
                      },
                    ),
                  ],
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildInfoRow(BuildContext context, String label, String value) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4.0),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            label,
            style: theme.textTheme.bodySmall?.copyWith(color: colorScheme.onSurfaceVariant),
          ),
          const SizedBox(width: 12),
          Flexible(
            child: Text(
              value,
              textAlign: TextAlign.end,
              style: theme.textTheme.bodySmall?.copyWith(
                fontWeight: FontWeight.w600,
                color: colorScheme.onSurface,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
