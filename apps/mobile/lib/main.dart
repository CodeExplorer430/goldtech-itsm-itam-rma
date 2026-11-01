import 'package:flutter/material.dart';
import 'services/api_service.dart';
import 'screens/task_list_screen.dart';
import 'screens/qr_scanner_screen.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(const GoldtechFieldApp());
}

class GoldtechFieldApp extends StatelessWidget {
  const GoldtechFieldApp({super.key});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Goldtech Field Companion',
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        useMaterial3: true,
        colorScheme: ColorScheme.fromSeed(
          seedColor: const Color(0xFF0F172A), // Slate 900
          brightness: Brightness.light,
        ),
        scaffoldBackgroundColor: const Color(0xFFF8FAFC), // Slate 50
        appBarTheme: const AppBarTheme(
          backgroundColor: Colors.white,
          elevation: 0,
          scrolledUnderElevation: 1,
          iconTheme: IconThemeData(color: Color(0xFF0F172A)),
          titleTextStyle: TextStyle(
            color: Color(0xFF0F172A),
            fontSize: 18,
            fontWeight: FontWeight.bold,
          ),
        ),
      ),
      home: const MainFieldNavigation(),
    );
  }
}

class MainFieldNavigation extends StatefulWidget {
  const MainFieldNavigation({super.key});

  @override
  State<MainFieldNavigation> createState() => _MainFieldNavigationState();
}

class _MainFieldNavigationState extends State<MainFieldNavigation> {
  int _currentIndex = 0;
  final MobileApiService _apiService = MobileApiService();

  @override
  Widget build(BuildContext context) {
    final screens = [
      TaskListScreen(
        apiService: _apiService,
        onOpenScanner: () => setState(() => _currentIndex = 1),
      ),
      QrScannerScreen(apiService: _apiService),
    ];

    return Scaffold(
      body: IndexedStack(
        index: _currentIndex,
        children: screens,
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _currentIndex,
        onDestinationSelected: (index) => setState(() => _currentIndex = index),
        destinations: const [
          NavigationDestination(
            icon: Icon(Icons.assignment_outlined),
            selectedIcon: Icon(Icons.assignment),
            label: 'Field Tasks',
          ),
          NavigationDestination(
            icon: Icon(Icons.qr_code_scanner_outlined),
            selectedIcon: Icon(Icons.qr_code_scanner),
            label: 'Scan QR',
          ),
        ],
      ),
    );
  }
}
