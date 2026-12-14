import 'package:url_launcher/url_launcher.dart';

/// Callback used to open a validated external Web Portal URL.
/// Injectable so unit and widget tests remain deterministic without platform channels.
typedef PortalUrlLauncher = Future<bool> Function(Uri uri);

/// Builds, validates, and opens strict HTTPS-only companion Web Portal links (ACC-13).
///
/// Only canonical allowlisted paths on the validated API origin or an explicit
/// `APPROVED_PORTAL_ORIGINS` entry are permitted. Credentials (`userInfo`),
/// query strings, fragments, non-HTTPS schemes, and non-allowlisted paths are
/// unconditionally rejected so tokens, passwords, or reset codes never appear in URLs.
class PortalLinks {
  static const String forgotPasswordPath = '/forgot-password';
  static const String accountSecurityPath = '/account';
  static const String resetPasswordPath = '/reset-password';
  static const String activateAccountPath = '/activate';

  static const Set<String> allowedPaths = <String>{
    forgotPasswordPath,
    accountSecurityPath,
    resetPasswordPath,
    activateAccountPath,
  };

  static const String _envPortalBaseUrl = String.fromEnvironment('PORTAL_BASE_URL');
  static const String _envApprovedPortalOrigins =
      String.fromEnvironment('APPROVED_PORTAL_ORIGINS');

  final String apiBaseUrl;
  final String? portalBaseUrl;
  final String? approvedPortalOrigins;
  final PortalUrlLauncher launcher;

  const PortalLinks({
    required this.apiBaseUrl,
    this.portalBaseUrl = _envPortalBaseUrl,
    this.approvedPortalOrigins = _envApprovedPortalOrigins,
    this.launcher = defaultLauncher,
  });

  static Future<bool> defaultLauncher(Uri uri) {
    return launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  /// True only when [path] is one of the canonical allowlisted account/recovery paths.
  static bool isAllowedPath(String? path) => path != null && allowedPaths.contains(path);

  /// Resolves a canonical Web Portal URI for [path] using [portalBaseUrl] when set,
  /// otherwise defaulting to the validated [apiBaseUrl] origin.
  ///
  /// Returns `null` (fail closed) for any invalid scheme, origin, structure, or path.
  static Uri? resolvePortalUri({
    required String apiBaseUrl,
    required String path,
    String? portalBaseUrl,
    String? approvedPortalOrigins,
  }) {
    if (!isAllowedPath(path)) {
      return null;
    }

    final configuredPortal = portalBaseUrl?.trim();
    final targetOriginRaw =
        (configuredPortal != null && configuredPortal.isNotEmpty) ? configuredPortal : apiBaseUrl;

    final origin = _parseStrictHttpsOrigin(targetOriginRaw);
    if (origin == null) {
      return null;
    }

    final candidate = Uri(
      scheme: 'https',
      host: origin.host,
      port: origin.hasPort && origin.port != 443 ? origin.port : null,
      path: path,
    );

    return tryValidatePortalUri(
      candidate,
      expectedPath: path,
      apiBaseUrl: apiBaseUrl,
      approvedPortalOrigins: approvedPortalOrigins,
    );
  }

  /// Final validation right before launching an external browser URI.
  static Uri? tryValidatePortalUri(
    Uri? uri, {
    required String expectedPath,
    required String apiBaseUrl,
    String? approvedPortalOrigins,
  }) {
    if (!isAllowedPath(expectedPath) || uri == null) {
      return null;
    }

    if (!uri.isAbsolute ||
        uri.scheme.toLowerCase() != 'https' ||
        uri.host.isEmpty ||
        uri.userInfo.isNotEmpty ||
        uri.hasQuery ||
        uri.hasFragment ||
        uri.query.isNotEmpty ||
        uri.fragment.isNotEmpty ||
        uri.path != expectedPath) {
      return null;
    }

    if (!_isApprovedOrigin(uri, apiBaseUrl: apiBaseUrl, approvedPortalOrigins: approvedPortalOrigins)) {
      return null;
    }

    return uri;
  }

  /// Resolves the validated URI for [path] using this instance's configuration.
  Uri? resolveUri(String path) {
    return resolvePortalUri(
      apiBaseUrl: apiBaseUrl,
      path: path,
      portalBaseUrl: portalBaseUrl,
      approvedPortalOrigins: approvedPortalOrigins,
    );
  }

  /// Resolves, re-validates, and opens [path] via [launcher]. Returns `false` if invalid or launch fails.
  Future<bool> openPortalPath(String path) async {
    final safeUri = tryValidatePortalUri(
      resolveUri(path),
      expectedPath: path,
      apiBaseUrl: apiBaseUrl,
      approvedPortalOrigins: approvedPortalOrigins,
    );
    if (safeUri == null) {
      return false;
    }

    try {
      return await launcher(safeUri);
    } catch (_) {
      return false;
    }
  }

  static bool _isApprovedOrigin(
    Uri candidate, {
    required String apiBaseUrl,
    String? approvedPortalOrigins,
  }) {
    final apiOrigin = _parseStrictHttpsOrigin(apiBaseUrl);
    if (apiOrigin != null && _sameOrigin(candidate, apiOrigin)) {
      return true;
    }

    final rawList = approvedPortalOrigins ?? '';
    for (final entry in rawList.split(RegExp(r'[;,]'))) {
      final approved = _parseStrictHttpsOrigin(entry);
      if (approved != null && _sameOrigin(candidate, approved)) {
        return true;
      }
    }

    return false;
  }

  static Uri? _parseStrictHttpsOrigin(String? raw) {
    if (raw == null) return null;
    final trimmed = raw.trim();
    if (trimmed.isEmpty || trimmed.contains('?') || trimmed.contains('#')) {
      return null;
    }

    final parsed = Uri.tryParse(trimmed);
    if (parsed == null ||
        !parsed.isAbsolute ||
        parsed.scheme.toLowerCase() != 'https' ||
        parsed.host.isEmpty ||
        parsed.userInfo.isNotEmpty ||
        parsed.hasQuery ||
        parsed.hasFragment ||
        (parsed.path.isNotEmpty && parsed.path != '/')) {
      return null;
    }

    return Uri(
      scheme: 'https',
      host: parsed.host.toLowerCase(),
      port: parsed.hasPort && parsed.port != 443 ? parsed.port : null,
    );
  }

  static bool _sameOrigin(Uri left, Uri right) {
    return left.scheme.toLowerCase() == right.scheme.toLowerCase() &&
        left.host.toLowerCase() == right.host.toLowerCase() &&
        left.port == right.port;
  }
}
