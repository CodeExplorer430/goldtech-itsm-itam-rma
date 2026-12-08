import 'package:flutter/material.dart';
import 'services/api_service.dart';
import 'screens/login_screen.dart';
import 'screens/task_list_screen.dart';
import 'screens/qr_scanner_screen.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(const GoldtechFieldApp());
}

class GoldtechFieldApp extends StatefulWidget {
  final MobileApiService? apiService;

  const GoldtechFieldApp({super.key, this.apiService});

  @override
  State<GoldtechFieldApp> createState() => _GoldtechFieldAppState();
}

class _GoldtechFieldAppState extends State<GoldtechFieldApp> {
  late final MobileApiService _apiService;

  @override
  void initState() {
    super.initState();
    const defaultApiUrl = String.fromEnvironment('API_BASE_URL', defaultValue: 'https://localhost:7080');
    _apiService = widget.apiService ?? MobileApiService(baseUrl: defaultApiUrl);
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Goldtech Field Companion',
      debugShowCheckedModeBanner: false,
      themeMode: ThemeMode.system,
      // Stitch Calm Blue-First Light Theme
      theme: ThemeData(
        useMaterial3: true,
        brightness: Brightness.light,
        colorScheme: const ColorScheme(
          brightness: Brightness.light,
          primary: Color(0xFF13548F), // Calm Blue-First Enterprise
          onPrimary: Colors.white,
          primaryContainer: Color(0xFFD3E4FF),
          onPrimaryContainer: Color(0xFF001C38),
          secondary: Color(0xFFBD9B48), // Gold Distinction
          onSecondary: Colors.white,
          secondaryContainer: Color(0xFFF6F0E0),
          onSecondaryContainer: Color(0xFF251A00),
          error: Color(0xFFB63C45),
          onError: Colors.white,
          surface: Color(0xFFFFFFFF),
          onSurface: Color(0xFF233449),
          surfaceContainerHighest: Color(0xFFEAF1F8),
          outline: Color(0xFFD9E3EF),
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
      // Stitch Dark Theme Tokens (D-T1 to D-T5 dark palettes)
      darkTheme: ThemeData(
        useMaterial3: true,
        brightness: Brightness.dark,
        colorScheme: const ColorScheme(
          brightness: Brightness.dark,
          primary: Color(0xFFA2C9FF),
          onPrimary: Color(0xFF00315B),
          primaryContainer: Color(0xFF13548F),
          onPrimaryContainer: Color(0xFFD3E4FF),
          secondary: Color(0xFFE7C26B),
          onSecondary: Color(0xFF3F2E00),
          secondaryContainer: Color(0xFF5A4300),
          onSecondaryContainer: Color(0xFFFFDF98),
          error: Color(0xFFFFB4AB),
          onError: Color(0xFF690005),
          surface: Color(0xFF152438),
          onSurface: Color(0xFFEAF1FF),
          surfaceContainerHighest: Color(0xFF203146),
          outline: Color(0xFF424750),
        ),
        scaffoldBackgroundColor: const Color(0xFF0A1C30), // Dark Canvas
        appBarTheme: const AppBarTheme(
          backgroundColor: Color(0xFF152438),
          elevation: 0,
          scrolledUnderElevation: 1,
          iconTheme: IconThemeData(color: Color(0xFFA2C9FF)),
          titleTextStyle: TextStyle(
            color: Color(0xFFEAF1FF),
            fontSize: 16,
            fontWeight: FontWeight.bold,
          ),
        ),
      ),
      home: AuthGate(apiService: _apiService),
    );
  }
}

class AuthGate extends StatefulWidget {
  final MobileApiService apiService;

  const AuthGate({super.key, required this.apiService});

  @override
  State<AuthGate> createState() => _AuthGateState();
}

class _AuthGateState extends State<AuthGate> {
  void _onAuthStateChanged() {
    setState(() {});
  }

  @override
  Widget build(BuildContext context) {
    if (!widget.apiService.isAuthenticated) {
      return LoginScreen(
        apiService: widget.apiService,
        onLoginSuccess: _onAuthStateChanged,
      );
    }

    return MainFieldNavigation(
      apiService: widget.apiService,
      onLogout: () async {
        await widget.apiService.logout();
        _onAuthStateChanged();
      },
    );
  }
}

class MainFieldNavigation extends StatefulWidget {
  final MobileApiService apiService;
  final VoidCallback onLogout;

  const MainFieldNavigation({
    super.key,
    required this.apiService,
    required this.onLogout,
  });

  @override
  State<MainFieldNavigation> createState() => _MainFieldNavigationState();
}

class _MainFieldNavigationState extends State<MainFieldNavigation> {
  int _currentIndex = 0;

  void _confirmLogout() {
    showDialog(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Sign Out of Terminal', style: TextStyle(fontSize: 16)),
        content: const Text(
          'Are you sure you want to revoke this field session and return to the login screen?',
          style: TextStyle(fontSize: 13),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            onPressed: () {
              Navigator.pop(context);
              widget.onLogout();
            },
            style: ElevatedButton.styleFrom(
              backgroundColor: const Color(0xFFB63C45),
              foregroundColor: Colors.white,
            ),
            child: const Text('Sign Out'),
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final screens = [
      TaskListScreen(
        apiService: widget.apiService,
        onOpenScanner: () => setState(() => _currentIndex = 1),
      ),
      QrScannerScreen(apiService: widget.apiService),
    ];

    final username = widget.apiService.currentUsername ?? 'Technician';
    final isWide = MediaQuery.of(context).size.width >= 600;

    return Scaffold(
      appBar: AppBar(
        title: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Text(
              'Goldtech Field Terminal',
              style: TextStyle(fontSize: 15, fontWeight: FontWeight.bold),
            ),
            Text(
              'Active Operator: $username',
              style: TextStyle(
                fontSize: 11,
                color: Theme.of(context).colorScheme.onSurface.withAlpha(160),
              ),
            ),
          ],
        ),
        actions: [
          IconButton(
            icon: const Icon(Icons.logout, size: 20),
            tooltip: 'Sign Out',
            onPressed: _confirmLogout,
          ),
        ],
      ),
      body: isWide
          ? Row(
              children: [
                NavigationRail(
                  selectedIndex: _currentIndex,
                  onDestinationSelected: (index) => setState(() => _currentIndex = index),
                  labelType: NavigationRailLabelType.all,
                  indicatorColor: Theme.of(context).colorScheme.primary.withAlpha(30),
                  destinations: const [
                    NavigationRailDestination(
                      icon: Icon(Icons.assignment_outlined),
                      selectedIcon: Icon(Icons.assignment),
                      label: Text('Field Tasks'),
                    ),
                    NavigationRailDestination(
                      icon: Icon(Icons.qr_code_scanner_outlined),
                      selectedIcon: Icon(Icons.qr_code_scanner),
                      label: Text('Scan QR'),
                    ),
                  ],
                ),
                const VerticalDivider(thickness: 1, width: 1),
                Expanded(
                  child: IndexedStack(
                    index: _currentIndex,
                    children: screens,
                  ),
                ),
              ],
            )
          : IndexedStack(
              index: _currentIndex,
              children: screens,
            ),
      bottomNavigationBar: isWide
          ? null
          : NavigationBar(
              selectedIndex: _currentIndex,
              onDestinationSelected: (index) => setState(() => _currentIndex = index),
              indicatorColor: Theme.of(context).colorScheme.primary.withAlpha(30),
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
