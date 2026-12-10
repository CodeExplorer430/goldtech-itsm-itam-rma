import 'package:flutter/material.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import '../main.dart';
import '../services/api_service.dart';
import '../widgets/field_transitions.dart';
import 'asset_detail_screen.dart';

class QrScannerScreen extends StatefulWidget {
  final MobileApiService apiService;
  final bool isActive;

  const QrScannerScreen({
    super.key,
    required this.apiService,
    this.isActive = true,
  });

  @override
  State<QrScannerScreen> createState() => _QrScannerScreenState();
}

class _QrScannerScreenState extends State<QrScannerScreen> {
  late final MobileScannerController _controller = MobileScannerController(
    detectionSpeed: DetectionSpeed.normal,
    facing: CameraFacing.back,
    torchEnabled: false,
    autoStart: widget.isActive,
  );

  bool _isProcessing = false;
  String? _errorMessage;

  @override
  void didUpdateWidget(covariant QrScannerScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.isActive != oldWidget.isActive) {
      if (widget.isActive) {
        _controller.start();
      } else {
        _controller.stop();
      }
    }
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  Future<void> _handleBarcode(BarcodeCapture capture) async {
    if (_isProcessing) return;

    final barcode = capture.barcodes.firstOrNull;
    if (barcode == null || barcode.rawValue == null) return;

    final rawValue = barcode.rawValue!.trim();
    await _resolveToken(rawValue);
  }

  Future<void> _resolveToken(String rawValue) async {
    setState(() {
      _isProcessing = true;
      _errorMessage = null;
    });

    try {
      final asset = await widget.apiService.lookupAssetByQrToken(rawValue);

      if (!mounted) return;
      await Navigator.push(
        context,
        FieldPageRoute(
          builder: (context) => AssetDetailScreen(
            asset: asset,
            apiService: widget.apiService,
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      final msg = e is ApiException ? e.toString() : 'Failed to resolve token: $e';
      setState(() {
        _errorMessage = msg;
      });
      _showErrorDialog(msg);
    } finally {
      if (mounted) {
        setState(() {
          _isProcessing = false;
        });
      }
    }
  }

  void _showErrorDialog(String error) {
    final colorScheme = Theme.of(context).colorScheme;
    showDialog<void>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        title: Row(
          children: [
            Icon(Icons.error_outline, color: colorScheme.error),
            const SizedBox(width: 8),
            const Expanded(
              child: Text('Scan Resolution Failed', style: TextStyle(fontSize: 16)),
            ),
          ],
        ),
        content: Text(error, style: const TextStyle(fontSize: 13)),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialogContext),
            child: const Text('Dismiss & Rescan'),
          ),
        ],
      ),
    );
  }

  void _showManualEntryDialog() {
    showDialog<void>(
      context: context,
      builder: (dialogContext) => _ManualTokenDialog(
        onLookup: (token) => _resolveToken(token),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final statusColors = FieldStatusColors.of(context);
    final disableAnimations = MediaQuery.disableAnimationsOf(context);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Scan Equipment QR Label'),
        actions: [
          IconButton(
            icon: ValueListenableBuilder<MobileScannerState>(
              valueListenable: _controller,
              builder: (context, state, _) {
                switch (state.torchState) {
                  case TorchState.on:
                    return Icon(Icons.flash_on, color: statusColors.brandGold);
                  default:
                    return const Icon(Icons.flash_off);
                }
              },
            ),
            tooltip: 'Toggle Flashlight',
            onPressed: () => _controller.toggleTorch(),
          ),
          IconButton(
            icon: const Icon(Icons.cameraswitch_outlined),
            tooltip: 'Switch Camera',
            onPressed: () => _controller.switchCamera(),
          ),
        ],
      ),
      body: Stack(
        children: [
          MobileScanner(
            controller: _controller,
            onDetect: _handleBarcode,
            errorBuilder: (context, error) {
              return Center(
                child: Padding(
                  padding: const EdgeInsets.all(24.0),
                  child: Card(
                    elevation: 1,
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(12),
                      side: BorderSide(color: colorScheme.outline),
                    ),
                    child: Padding(
                      padding: const EdgeInsets.all(24.0),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(Icons.no_photography_outlined, size: 48, color: statusColors.brandGold),
                          const SizedBox(height: 12),
                          Text(
                            'Camera Unavailable / Permission Denied',
                            style: theme.textTheme.titleMedium?.copyWith(
                              fontWeight: FontWeight.bold,
                              color: colorScheme.onSurface,
                            ),
                            textAlign: TextAlign.center,
                          ),
                          const SizedBox(height: 8),
                          Text(
                            error.errorDetails?.message ??
                                'Grant camera access in device settings or enter the 64-hex token manually.',
                            style: theme.textTheme.bodySmall?.copyWith(
                              color: colorScheme.onSurfaceVariant,
                            ),
                            textAlign: TextAlign.center,
                          ),
                          const SizedBox(height: 16),
                          ElevatedButton.icon(
                            style: ElevatedButton.styleFrom(
                              backgroundColor: colorScheme.primary,
                              foregroundColor: colorScheme.onPrimary,
                              minimumSize: const Size(0, 48),
                            ),
                            icon: const Icon(Icons.keyboard),
                            label: const Text('Enter QR Token Manually'),
                            onPressed: _showManualEntryDialog,
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              );
            },
          ),

          // Stitch 240x240dp Reticle Viewport (hidden when camera has error)
          ValueListenableBuilder<MobileScannerState>(
            valueListenable: _controller,
            builder: (context, state, _) {
              if (state.error != null) {
                return const SizedBox.shrink();
              }
              return Center(
                child: AnimatedContainer(
                  duration: disableAnimations ? Duration.zero : const Duration(milliseconds: 180),
                  width: 240,
                  height: 240,
                  decoration: BoxDecoration(
                    border: Border.all(
                      color: _isProcessing ? const Color(0xFFE7C26B) : Colors.white,
                      width: 2.5,
                    ),
                    borderRadius: BorderRadius.circular(16),
                  ),
                ),
              );
            },
          ),

          // Bottom Guidance Bar (dark scrim over live viewfinder)
          Positioned(
            bottom: 24,
            left: 20,
            right: 20,
            child: Card(
              color: const Color(0xFF0A1C30).withAlpha(230),
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(12),
                side: BorderSide(color: Colors.white.withAlpha(40)),
              ),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
                child: Row(
                  children: [
                    if (_isProcessing)
                      const SizedBox(
                        width: 18,
                        height: 18,
                        child: CircularProgressIndicator(color: Colors.white, strokeWidth: 2),
                      )
                    else
                      const Icon(Icons.qr_code, color: Colors.white, size: 20),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Text(
                        _isProcessing
                            ? 'Looking up asset...'
                            : 'Align 240×240 frame with asset QR code',
                        style: const TextStyle(color: Colors.white, fontSize: 12),
                      ),
                    ),
                    TextButton(
                      style: TextButton.styleFrom(minimumSize: const Size(48, 48)),
                      onPressed: _showManualEntryDialog,
                      child: const Text(
                        'Manual',
                        style: TextStyle(
                          color: Color(0xFFE7C26B),
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),

          if (_errorMessage != null)
            Positioned(
              top: 16,
              left: 20,
              right: 20,
              child: MaterialBanner(
                backgroundColor: colorScheme.errorContainer,
                content: Text(
                  _errorMessage!,
                  style: TextStyle(color: colorScheme.onErrorContainer, fontSize: 12),
                ),
                actions: [
                  TextButton(
                    onPressed: () => setState(() => _errorMessage = null),
                    child: Text('Dismiss', style: TextStyle(color: colorScheme.onErrorContainer)),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class _ManualTokenDialog extends StatefulWidget {
  final ValueChanged<String> onLookup;

  const _ManualTokenDialog({required this.onLookup});

  @override
  State<_ManualTokenDialog> createState() => _ManualTokenDialogState();
}

class _ManualTokenDialogState extends State<_ManualTokenDialog> {
  final TextEditingController _textController = TextEditingController();

  @override
  void dispose() {
    _textController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    return AlertDialog(
      title: const Text('Manual Token Lookup', style: TextStyle(fontSize: 16)),
      content: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            'Enter the 64-character hexadecimal token from an asset label:',
            style: TextStyle(fontSize: 12, color: colorScheme.onSurfaceVariant),
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _textController,
            autocorrect: false,
            enableSuggestions: false,
            maxLength: 76,
            decoration: const InputDecoration(
              labelText: 'QR Token (64-hex)',
              border: OutlineInputBorder(),
              hintText: '64-character hex token or gtq://asset/<64-hex>',
            ),
          ),
        ],
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.pop(context),
          child: const Text('Cancel'),
        ),
        ElevatedButton(
          style: ElevatedButton.styleFrom(
            backgroundColor: colorScheme.primary,
            foregroundColor: colorScheme.onPrimary,
          ),
          onPressed: () {
            final entered = _textController.text.trim();
            Navigator.pop(context);
            widget.onLookup(entered);
          },
          child: const Text('Lookup Asset'),
        ),
      ],
    );
  }
}
