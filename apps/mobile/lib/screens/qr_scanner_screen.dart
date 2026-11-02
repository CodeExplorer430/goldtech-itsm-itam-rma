import 'package:flutter/material.dart';
import 'package:mobile_scanner/mobile_scanner.dart';
import '../services/api_service.dart';
import 'asset_detail_screen.dart';

class QrScannerScreen extends StatefulWidget {
  final MobileApiService apiService;

  const QrScannerScreen({super.key, required this.apiService});

  @override
  State<QrScannerScreen> createState() => _QrScannerScreenState();
}

class _QrScannerScreenState extends State<QrScannerScreen> {
  final MobileScannerController _controller = MobileScannerController(
    detectionSpeed: DetectionSpeed.normal,
    facing: CameraFacing.back,
    torchEnabled: false,
  );

  bool _isProcessing = false;
  String? _errorMessage;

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
        MaterialPageRoute(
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
    showDialog(
      context: context,
      builder: (context) => AlertDialog(
        title: const Row(
          children: [
            Icon(Icons.error_outline, color: Color(0xFFB63C45)),
            SizedBox(width: 8),
            Text('Scan Resolution Failed', style: TextStyle(fontSize: 16)),
          ],
        ),
        content: Text(error, style: const TextStyle(fontSize: 13)),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Dismiss & Rescan'),
          ),
        ],
      ),
    );
  }

  void _showManualEntryDialog() {
    final textController = TextEditingController(text: 'gtq_v1_00000000-0000-0000-0000-000000000001');
    showDialog(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Manual Token Lookup', style: TextStyle(fontSize: 16)),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Text(
              'Enter the opaque token from damaged label or testing environment:',
              style: TextStyle(fontSize: 12),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: textController,
              decoration: const InputDecoration(
                labelText: 'Opaque QR Token',
                border: OutlineInputBorder(),
                hintText: 'e.g. gtq_v1_00000000-0000-0000-0000-000000000001',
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
              backgroundColor: const Color(0xFF13548F),
              foregroundColor: Colors.white,
            ),
            onPressed: () {
              Navigator.pop(context);
              _resolveToken(textController.text.trim());
            },
            child: const Text('Lookup Asset'),
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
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
                    return const Icon(Icons.flash_on, color: Color(0xFFBD9B48)); // Gold active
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
              // M-F2-ERR: Camera Denied / Unavailable Fallback Card
              return Center(
                child: Padding(
                  padding: const EdgeInsets.all(24.0),
                  child: Card(
                    elevation: 2,
                    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(16)),
                    child: Padding(
                      padding: const EdgeInsets.all(24.0),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const Icon(Icons.no_photography_outlined, size: 48, color: Color(0xFFBD9B48)),
                          const SizedBox(height: 12),
                          const Text(
                            'Camera Unavailable / Permission Denied',
                            style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
                            textAlign: TextAlign.center,
                          ),
                          const SizedBox(height: 8),
                          Text(
                            error.errorDetails?.message ?? 'Grant camera access in device settings or enter token manually.',
                            style: const TextStyle(fontSize: 12, color: Color(0xFF596A7E)),
                            textAlign: TextAlign.center,
                          ),
                          const SizedBox(height: 16),
                          ElevatedButton.icon(
                            style: ElevatedButton.styleFrom(
                              backgroundColor: const Color(0xFF13548F),
                              foregroundColor: Colors.white,
                            ),
                            icon: const Icon(Icons.keyboard),
                            label: const Text('Enter Opaque Token Manually'),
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

          // Stitch 240x240dp Reticle Viewport
          Center(
            child: Container(
              width: 240,
              height: 240,
              decoration: BoxDecoration(
                border: Border.all(
                  color: _isProcessing ? const Color(0xFFBD9B48) : Colors.white,
                  width: 2.5,
                ),
                borderRadius: BorderRadius.circular(16),
              ),
            ),
          ),

          // Bottom Guidance Bar
          Positioned(
            bottom: 24,
            left: 20,
            right: 20,
            child: Card(
              color: const Color(0xFF233449).withAlpha(220),
              shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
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
                          ? 'Validating token with server authority...'
                          : 'Align 240×240 frame with asset QR code',
                        style: const TextStyle(color: Colors.white, fontSize: 12),
                      ),
                    ),
                    TextButton(
                      onPressed: _showManualEntryDialog,
                      child: const Text('Manual', style: TextStyle(color: Color(0xFFBD9B48), fontWeight: FontWeight.bold)),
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
                backgroundColor: const Color(0xFFB63C45),
                content: Text(
                  _errorMessage!,
                  style: const TextStyle(color: Colors.white, fontSize: 12),
                ),
                actions: [
                  TextButton(
                    onPressed: () => setState(() => _errorMessage = null),
                    child: const Text('Dismiss', style: TextStyle(color: Colors.white)),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}
