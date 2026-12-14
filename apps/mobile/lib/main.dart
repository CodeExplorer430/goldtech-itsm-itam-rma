import 'package:flutter/material.dart';
import 'services/api_service.dart';
import 'services/portal_links.dart';
import 'screens/login_screen.dart';
import 'screens/main_navigation.dart';
import 'theme/field_theme.dart';

export 'screens/main_navigation.dart';
export 'theme/field_theme.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(const GoldtechFieldApp());
}

class GoldtechFieldApp extends StatefulWidget {
  final MobileApiService? apiService;
  final PortalLinks? portalLinks;
  final ThemeMode themeMode;

  const GoldtechFieldApp({
    super.key,
    this.apiService,
    this.portalLinks,
    this.themeMode = ThemeMode.system,
  });

  static ThemeData buildLightTheme() => buildFieldLightTheme();

  static ThemeData buildDarkTheme() => buildFieldDarkTheme();

  @override
  State<GoldtechFieldApp> createState() => _GoldtechFieldAppState();
}

class _GoldtechFieldAppState extends State<GoldtechFieldApp> {
  late MobileApiService _apiService;
  late bool _ownsApiService;

  @override
  void initState() {
    super.initState();
    const defaultApiUrl = String.fromEnvironment('API_BASE_URL', defaultValue: 'https://localhost:7080');
    _ownsApiService = widget.apiService == null;
    _apiService = widget.apiService ??
        MobileApiService(
          baseUrl: defaultApiUrl,
          sessionStorage: SecureSessionStorage(
            fallbackTombstoneStore: FileLogoutTombstoneStore.appPrivate(),
          ),
        );
  }

  @override
  void didUpdateWidget(covariant GoldtechFieldApp oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.apiService != null && widget.apiService != _apiService) {
      if (_ownsApiService) {
        _apiService.dispose();
      }
      _ownsApiService = false;
      _apiService = widget.apiService!;
    }
  }

  @override
  void dispose() {
    if (_ownsApiService) {
      _apiService.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Goldtech Field',
      debugShowCheckedModeBanner: false,
      themeMode: widget.themeMode,
      theme: GoldtechFieldApp.buildLightTheme(),
      darkTheme: GoldtechFieldApp.buildDarkTheme(),
      home: AuthGate(
        apiService: _apiService,
        portalLinks: widget.portalLinks,
      ),
    );
  }
}

class AuthGate extends StatefulWidget {
  final MobileApiService apiService;
  final PortalLinks? portalLinks;

  const AuthGate({
    super.key,
    required this.apiService,
    this.portalLinks,
  });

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
    // MobileApiService.logout() synchronously wipes in-memory credentials before
    // its first await, so AuthGate transitions to LoginScreen immediately.
    final logoutFuture = widget.apiService.logout();
    if (mounted) {
      Navigator.of(context).popUntil((route) => route.isFirst);
      setState(() {
        _isRestoringSession = false;
        _authNoticeMessage = null;
      });
    }

    final result = await logoutFuture;
    if (!mounted || widget.apiService.isAuthenticated || result.superseded) {
      return;
    }

    if (!result.remoteRevoked && result.noticeMessage != null) {
      setState(() {
        _authNoticeMessage = result.noticeMessage;
      });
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
        portalLinks: widget.portalLinks,
        initialErrorMessage: _authNoticeMessage,
        onLoginSuccess: _onAuthStateChanged,
      );
    }

    return MainFieldNavigation(
      apiService: widget.apiService,
      portalLinks: widget.portalLinks,
      onLogout: _handleLogout,
    );
  }
}
