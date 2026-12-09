import 'package:flutter/material.dart';
import 'services/api_service.dart';
import 'screens/login_screen.dart';
import 'screens/task_list_screen.dart';
import 'screens/qr_scanner_screen.dart';

/// Semantic status colors adapted for both Light and Dark Material 3 themes.
@immutable
class FieldStatusColors extends ThemeExtension<FieldStatusColors> {
  final Color success;
  final Color warning;
  final Color danger;
  final Color brandGold;

  const FieldStatusColors({
    required this.success,
    required this.warning,
    required this.danger,
    required this.brandGold,
  });

  static const light = FieldStatusColors(
    success: Color(0xFF1F6B48),
    warning: Color(0xFF8C530A),
    danger: Color(0xFFB63C45),
    brandGold: Color(0xFF765A09),
  );

  static const dark = FieldStatusColors(
    success: Color(0xFF7AD9A8),
    warning: Color(0xFFF2B863),
    danger: Color(0xFFFFB4AB),
    brandGold: Color(0xFFE7C26B),
  );

  static FieldStatusColors of(BuildContext context) {
    return Theme.of(context).extension<FieldStatusColors>() ??
        (Theme.of(context).brightness == Brightness.dark ? dark : light);
  }

  /// Resolves semantic color and icon for a condition string without relying on color alone.
  (Color color, IconData icon) styleForCondition(String? condition, ColorScheme colorScheme) {
    switch ((condition ?? '').trim().toLowerCase()) {
      case 'good':
      case 'excellent':
      case 'inservice':
        return (success, Icons.check_circle_outline);
      case 'fair':
        return (warning, Icons.warning_amber_rounded);
      case 'poor':
      case 'needsrepair':
      case 'damaged':
        return (danger, Icons.error_outline);
      default:
        return (colorScheme.onSurfaceVariant, Icons.help_outline);
    }
  }

  @override
  FieldStatusColors copyWith({
    Color? success,
    Color? warning,
    Color? danger,
    Color? brandGold,
  }) {
    return FieldStatusColors(
      success: success ?? this.success,
      warning: warning ?? this.warning,
      danger: danger ?? this.danger,
      brandGold: brandGold ?? this.brandGold,
    );
  }

  @override
  FieldStatusColors lerp(ThemeExtension<FieldStatusColors>? other, double t) {
    if (other is! FieldStatusColors) return this;
    return FieldStatusColors(
      success: Color.lerp(success, other.success, t) ?? success,
      warning: Color.lerp(warning, other.warning, t) ?? warning,
      danger: Color.lerp(danger, other.danger, t) ?? danger,
      brandGold: Color.lerp(brandGold, other.brandGold, t) ?? brandGold,
    );
  }
}

class _ReducedMotionPageTransitionsBuilder extends PageTransitionsBuilder {
  const _ReducedMotionPageTransitionsBuilder();

  @override
  Widget buildTransitions<T>(
    PageRoute<T> route,
    BuildContext context,
    Animation<double> animation,
    Animation<double> secondaryAnimation,
    Widget child,
  ) {
    if (MediaQuery.disableAnimationsOf(context)) {
      return child;
    }
    return const FadeUpwardsPageTransitionsBuilder().buildTransitions(
      route,
      context,
      animation,
      secondaryAnimation,
      child,
    );
  }
}

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(const GoldtechFieldApp());
}

class GoldtechFieldApp extends StatefulWidget {
  final MobileApiService? apiService;
  final ThemeMode themeMode;

  const GoldtechFieldApp({
    super.key,
    this.apiService,
    this.themeMode = ThemeMode.system,
  });

  static ThemeData buildLightTheme() {
    const colorScheme = ColorScheme(
      brightness: Brightness.light,
      primary: Color(0xFF13548F),
      onPrimary: Colors.white,
      primaryContainer: Color(0xFFD3E4FF),
      onPrimaryContainer: Color(0xFF001C38),
      secondary: Color(0xFF765A09),
      onSecondary: Colors.white,
      secondaryContainer: Color(0xFFF6F0E0),
      onSecondaryContainer: Color(0xFF5A4300),
      error: Color(0xFFB63C45),
      onError: Colors.white,
      errorContainer: Color(0xFFFFDAD6),
      onErrorContainer: Color(0xFF93000A),
      surface: Color(0xFFFFFFFF),
      onSurface: Color(0xFF233449),
      onSurfaceVariant: Color(0xFF4A5A6E),
      surfaceContainerHighest: Color(0xFFEAF1F8),
      outline: Color(0xFFD9E3EF),
      outlineVariant: Color(0xFFC2C7D1),
    );

    return ThemeData(
      useMaterial3: true,
      brightness: Brightness.light,
      colorScheme: colorScheme,
      scaffoldBackgroundColor: const Color(0xFFF5F8FC),
      extensions: const [FieldStatusColors.light],
      pageTransitionsTheme: const PageTransitionsTheme(
        builders: {
          TargetPlatform.android: _ReducedMotionPageTransitionsBuilder(),
          TargetPlatform.linux: _ReducedMotionPageTransitionsBuilder(),
        },
      ),
      appBarTheme: const AppBarTheme(
        backgroundColor: Color(0xFFFFFFFF),
        foregroundColor: Color(0xFF233449),
        elevation: 0,
        scrolledUnderElevation: 1,
        iconTheme: IconThemeData(color: Color(0xFF13548F)),
        titleTextStyle: TextStyle(
          color: Color(0xFF233449),
          fontSize: 16,
          fontWeight: FontWeight.bold,
        ),
      ),
    );
  }

  static ThemeData buildDarkTheme() {
    const colorScheme = ColorScheme(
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
      errorContainer: Color(0xFF93000A),
      onErrorContainer: Color(0xFFFFDAD6),
      surface: Color(0xFF152438),
      onSurface: Color(0xFFEAF1FF),
      onSurfaceVariant: Color(0xFFB6C4D8),
      surfaceContainerHighest: Color(0xFF203146),
      outline: Color(0xFF42536A),
      outlineVariant: Color(0xFF314257),
    );

    return ThemeData(
      useMaterial3: true,
      brightness: Brightness.dark,
      colorScheme: colorScheme,
      scaffoldBackgroundColor: const Color(0xFF0A1C30),
      extensions: const [FieldStatusColors.dark],
      pageTransitionsTheme: const PageTransitionsTheme(
        builders: {
          TargetPlatform.android: _ReducedMotionPageTransitionsBuilder(),
          TargetPlatform.linux: _ReducedMotionPageTransitionsBuilder(),
        },
      ),
      appBarTheme: const AppBarTheme(
        backgroundColor: Color(0xFF152438),
        foregroundColor: Color(0xFFEAF1FF),
        elevation: 0,
        scrolledUnderElevation: 1,
        iconTheme: IconThemeData(color: Color(0xFFA2C9FF)),
        titleTextStyle: TextStyle(
          color: Color(0xFFEAF1FF),
          fontSize: 16,
          fontWeight: FontWeight.bold,
        ),
      ),
    );
  }

  @override
  State<GoldtechFieldApp> createState() => _GoldtechFieldAppState();
}

class _GoldtechFieldAppState extends State<GoldtechFieldApp> {
  late MobileApiService _apiService;

  @override
  void initState() {
    super.initState();
    const defaultApiUrl = String.fromEnvironment('API_BASE_URL', defaultValue: 'https://localhost:7080');
    _apiService = widget.apiService ??
        MobileApiService(
          baseUrl: defaultApiUrl,
          sessionStorage: const SecureSessionStorage(),
        );
  }

  @override
  void didUpdateWidget(covariant GoldtechFieldApp oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.apiService != null && widget.apiService != _apiService) {
      _apiService = widget.apiService!;
    }
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Goldtech Field Companion',
      debugShowCheckedModeBanner: false,
      themeMode: widget.themeMode,
      theme: GoldtechFieldApp.buildLightTheme(),
      darkTheme: GoldtechFieldApp.buildDarkTheme(),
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
  bool _isRestoringSession = false;
  String? _authNoticeMessage;

  @override
  void initState() {
    super.initState();
    widget.apiService.onUnauthorized = _handleUnauthorized;
    if (!widget.apiService.isAuthenticated && widget.apiService.hasSessionStorage) {
      _restoreAndVerifySession();
    }
  }

  @override
  void didUpdateWidget(covariant AuthGate oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.apiService != widget.apiService) {
      if (oldWidget.apiService.onUnauthorized == _handleUnauthorized) {
        oldWidget.apiService.onUnauthorized = null;
      }
      widget.apiService.onUnauthorized = _handleUnauthorized;
      _authNoticeMessage = null;
      _isRestoringSession = false;
      if (!widget.apiService.isAuthenticated && widget.apiService.hasSessionStorage) {
        _restoreAndVerifySession();
      }
    }
  }

  @override
  void dispose() {
    if (widget.apiService.onUnauthorized == _handleUnauthorized) {
      widget.apiService.onUnauthorized = null;
    }
    super.dispose();
  }

  void _handleUnauthorized() {
    if (!mounted) return;
    Navigator.of(context).popUntil((route) => route.isFirst);
    setState(() {
      _isRestoringSession = false;
      _authNoticeMessage = 'Session expired or was replaced. Please sign in again.';
    });
  }

  Future<void> _restoreAndVerifySession() async {
    setState(() => _isRestoringSession = true);
    try {
      final result = await widget.apiService.restoreVerifiedSession();
      if (!mounted) return;
      if (result.status != SessionRestoreStatus.superseded) {
        _authNoticeMessage = result.isAuthenticated ? null : result.message;
      }
    } catch (_) {
      // Fail closed: any error leaves user on LoginScreen.
      if (mounted && !widget.apiService.isAuthenticated) {
        _authNoticeMessage = 'Could not verify your saved session. Please sign in again.';
      }
    } finally {
      if (mounted) {
        setState(() => _isRestoringSession = false);
      }
    }
  }

  void _onAuthStateChanged() {
    setState(() {
      _authNoticeMessage = null;
    });
  }

  Future<void> _handleLogout() async {
    try {
      await widget.apiService.logout();
      if (!mounted) return;
      _onAuthStateChanged();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Sign out failed: $e'),
          backgroundColor: Theme.of(context).colorScheme.error,
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_isRestoringSession) {
      return Scaffold(
        body: Center(
          child: CircularProgressIndicator(
            color: Theme.of(context).colorScheme.primary,
          ),
        ),
      );
    }

    if (!widget.apiService.isAuthenticated) {
      return LoginScreen(
        apiService: widget.apiService,
        initialErrorMessage: _authNoticeMessage,
        onLoginSuccess: _onAuthStateChanged,
      );
    }

    return MainFieldNavigation(
      apiService: widget.apiService,
      onLogout: _handleLogout,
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
    final colorScheme = Theme.of(context).colorScheme;
    showDialog<void>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        title: const Text('Sign Out of Terminal', style: TextStyle(fontSize: 16)),
        content: const Text(
          'Are you sure you want to revoke this field session and return to the login screen?',
          style: TextStyle(fontSize: 13),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialogContext),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            onPressed: () {
              Navigator.pop(dialogContext);
              widget.onLogout();
            },
            style: ElevatedButton.styleFrom(
              backgroundColor: colorScheme.error,
              foregroundColor: colorScheme.onError,
            ),
            child: const Text('Sign Out'),
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    final screens = [
      TaskListScreen(
        apiService: widget.apiService,
        onOpenScanner: () => setState(() => _currentIndex = 1),
      ),
      QrScannerScreen(
        apiService: widget.apiService,
        isActive: _currentIndex == 1,
      ),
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
                color: colorScheme.onSurfaceVariant,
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
                  indicatorColor: colorScheme.primary.withAlpha(30),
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
              indicatorColor: colorScheme.primary.withAlpha(30),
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
