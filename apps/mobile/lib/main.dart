import 'package:flutter/material.dart';
import 'services/api_service.dart';
import 'screens/task_list_screen.dart';
import 'screens/qr_scanner_screen.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(const GoldtechFieldApp());
}

class GoldtechFieldApp extends StatelessWidget {
  final MobileApiService? apiService;

  const GoldtechFieldApp({super.key, this.apiService});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Goldtech Field Companion',
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        useMaterial3: true,
        colorScheme: const ColorScheme(
          brightness: Brightness.light,
          primary: Color(0xFF13548F), // Calm Blue-First Enterprise
          onPrimary: Colors.white,
          secondary: Color(0xFFBD9B48), // Gold Accent
          onSecondary: Colors.white,
          error: Color(0xFFB63C45),
          onError: Colors.white,
          surface: Color(0xFFFFFFFF),
          onSurface: Color(0xFF233449),
          surfaceContainerHighest: Color(0xFFEAF1F8),
        ),
        scaffoldBackgroundColor: const Color(0xFFF5F8FC), // Canvas background
        appBarTheme: const AppBarTheme(
          backgroundColor: Colors.white,
          elevation: 0,
          scrolledUnderElevation: 1,
          iconTheme: IconThemeData(color: Color(0xFF13548F)),
          titleTextStyle: TextStyle(
            color: Color(0xFF233449),
            fontSize: 16,
            fontWeight: FontWeight.bold,
          ),
        ),
      ),
      home: MainFieldNavigation(apiService: apiService ?? MobileApiService()),
    );
  }
}

class MainFieldNavigation extends StatefulWidget {
  final MobileApiService apiService;

  const MainFieldNavigation({super.key, required this.apiService});

  @override
  State<MainFieldNavigation> createState() => _MainFieldNavigationState();
}

class _MainFieldNavigationState extends State<MainFieldNavigation> {
  int _currentIndex = 0;

  @override
  Widget build(BuildContext context) {
    final screens = [
      TaskListScreen(
        apiService: widget.apiService,
        onOpenScanner: () => setState(() => _currentIndex = 1),
      ),
      QrScannerScreen(apiService: widget.apiService),
    ];

    return Scaffold(
      body: IndexedStack(
        index: _currentIndex,
        children: screens,
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _currentIndex,
        onDestinationSelected: (index) => setState(() => _currentIndex = index),
        indicatorColor: const Color(0xFF13548F).withAlpha(30),
        destinations: const [
          NavigationDestination(
            icon: Icon(Icons.assignment_outlined),
            selectedIcon: Icon(Icons.assignment, color: Color(0xFF13548F)),
            label: 'Field Tasks',
          ),
          NavigationDestination(
            icon: Icon(Icons.qr_code_scanner_outlined),
            selectedIcon: Icon(Icons.qr_code_scanner, color: Color(0xFF13548F)),
            label: 'Scan QR',
          ),
        ],
      ),
    );
  }
}
