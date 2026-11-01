import 'package:flutter/material.dart';

void main() => runApp(const GoldtechFieldApp());

class GoldtechFieldApp extends StatelessWidget {
  const GoldtechFieldApp({super.key});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Goldtech Field',
      theme: ThemeData(useMaterial3: true, colorSchemeSeed: Colors.indigo),
      home: const Scaffold(
        appBar: _FieldAppBar(),
        body: SafeArea(
          child: Center(
            child: Padding(
              padding: EdgeInsets.all(24),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(Icons.qr_code_scanner, size: 60),
                  SizedBox(height: 20),
                  Text('Field Maintenance Companion', style: TextStyle(fontSize: 22)),
                  SizedBox(height: 12),
                  Text('QR scanning, asset lookup and field notes are not yet implemented.', textAlign: TextAlign.center),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _FieldAppBar extends StatelessWidget implements PreferredSizeWidget {
  const _FieldAppBar();
  @override
  Size get preferredSize => const Size.fromHeight(kToolbarHeight);
  @override
  Widget build(BuildContext context) => AppBar(title: const Text('Goldtech Field'));
}
