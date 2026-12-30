import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:mobile_scanner/mobile_scanner.dart';

/// Opens the camera and returns the QR code or barcode it read, or null when closed. A provider, so tests can do without a camera.
final codeScannerProvider = Provider<Future<String?> Function(BuildContext context, String title)>((ref) =>
    (context, title) => Navigator.of(context).push<String>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => _ScanScreen(title: title))));

class _ScanScreen extends StatefulWidget {
  const _ScanScreen({required this.title});
  final String title;

  @override
  State<_ScanScreen> createState() => _ScanScreenState();
}

class _ScanScreenState extends State<_ScanScreen> {
  // Our labels and ID cards are QR codes; older library stickers are often barcodes
  final _camera = MobileScannerController(formats: const [BarcodeFormat.qrCode, BarcodeFormat.code128, BarcodeFormat.code39, BarcodeFormat.ean13]);
  bool _read = false;

  @override
  void dispose() {
    _camera.dispose();
    super.dispose();
  }

  void _found(BarcodeCapture c) {
    final code = c.barcodes.map((b) => b.rawValue?.trim() ?? '').where((v) => v.isNotEmpty).firstOrNull;
    if (code == null || _read || !mounted) return;
    _read = true;
    Navigator.of(context).pop(code);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        backgroundColor: Colors.black,
        appBar: AppBar(
          title: Text(widget.title),
          actions: [IconButton(tooltip: 'Light', icon: const Icon(Icons.flashlight_on_outlined), onPressed: () => _camera.toggleTorch())],
        ),
        body: Stack(alignment: Alignment.center, children: [
          MobileScanner(
            controller: _camera,
            onDetect: _found,
            errorBuilder: (context, e) => ColoredBox(
              color: Theme.of(context).colorScheme.surface,
              child: Center(
                child: Padding(
                  padding: const EdgeInsets.all(32),
                  child: Text(
                    e.errorCode == MobileScannerErrorCode.permissionDenied
                        ? 'The app may not use the camera. Allow it in the phone\'s settings, or go back and type the number.'
                        : 'The camera could not be opened. Go back and type the number.',
                    textAlign: TextAlign.center,
                  ),
                ),
              ),
            ),
          ),
          IgnorePointer(
            child: Container(
              width: 240,
              height: 240,
              decoration: BoxDecoration(border: Border.all(color: Colors.white, width: 3), borderRadius: BorderRadius.circular(20)),
            ),
          ),
        ]),
      );
}
