import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';
import 'package:http/http.dart' as http;
import '../models/asset_model.dart';
import '../models/field_task_model.dart';
import '../models/inspection_model.dart';
import 'session_storage.dart';
import 'token_hash.dart';

export 'session_storage.dart';
export 'token_hash.dart';

part 'api_service_auth.dart';
part 'api_service_field.dart';

class ApiException implements Exception {
  final int statusCode;
  final String title;
  final String? detail;
  final String? code;
  final String? correlationId;

  const ApiException(
    this.statusCode,
    this.title, [
    this.detail,
    this.code,
    this.correlationId,
  ]);

  @override
  String toString() {
    final refSuffix =
        correlationId != null && correlationId!.isNotEmpty ? ', ref: $correlationId' : '';
    if (detail != null && detail!.isNotEmpty) {
      return '$title: $detail (HTTP $statusCode$refSuffix)';
    }
    return '$title (HTTP $statusCode$refSuffix)';
  }
}

class SessionRestoreResult {
  final SessionRestoreStatus status;
  final String? message;

  const SessionRestoreResult(this.status, [this.message]);

  bool get isAuthenticated => status == SessionRestoreStatus.authenticated;
}

enum SessionRestoreStatus {
  authenticated,
  noSession,
  revoked,
  unauthorizedRole,
  serverUnavailable,
  invalidResponse,
  superseded,
}

class LogoutResult {
  final bool remoteRevoked;
  final bool localStorageCleared;
  final bool superseded;
  final String? noticeMessage;

  const LogoutResult({
    required this.remoteRevoked,
    required this.localStorageCleared,
    this.superseded = false,
    this.noticeMessage,
  });
}

class MobileApiService {
  static final RegExp _qrTokenRegex = RegExp(r'^[0-9a-fA-F]{64}$');
  static final RegExp _scriptStyleTagRegex =
      RegExp(r'<(script|style)\b[^>]*>[\s\S]*?</\1>', caseSensitive: false);
  static final RegExp _htmlTagRegex = RegExp(r'<[^>]*>');
  static final RegExp _controlCharRegex = RegExp(r'[\x00-\x1F\x7F]');
  static final RegExp _whitespaceRegex = RegExp(r'\s+');
  static final RegExp _bearerTokenRegex =
      RegExp(r'Bearer\s+[A-Za-z0-9\-._~+/]+=*', caseSensitive: false);
  static final RegExp _safeCodeRegex = RegExp(r'^[A-Za-z0-9_.-]{1,64}$');
  static final RegExp _safeCorrelationIdRegex = RegExp(r'^[A-Za-z0-9._:-]{1,64}$');
  static final Random _secureRandom = Random.secure();
  static const Set<String> allowedFieldRoles = {'Technician', 'Supervisor'};

  static const Map<String, String> _knownProblemMessages = <String, String>{
    'invalid_credentials':
        'Invalid username or password, or account temporarily locked. Use your full @goldtech.example email.',
    'account_expired':
        'Your temporary access has expired. Contact an authorized Goldtech administrator.',
    'reauthentication_required':
        'Please re-authenticate in the Goldtech Web Portal to continue.',
    'invalid_or_expired_credential':
        'This activation or password-reset credential is invalid or has expired.',
    'session_revoked': 'Previous session expired or was revoked. Please sign in again.',
    'unauthenticated': 'Please re-authenticate your technician session.',
    'forbidden_role':
        'Access denied: Technician or Supervisor role is required to use Goldtech Field.',
    'forbidden': 'You do not have permission for this operation.',
    'not_found': 'Record absent or outside your resource scope.',
    'stale_version': 'Record was updated by another user. Reload and try again.',
    'precondition_required': 'Record version header is required. Reload and try again.',
    'rate_limited': 'Too many requests. Please wait a moment and try again.',
    'too_many_requests': 'Too many requests. Please wait a moment and try again.',
    'service_unavailable': 'Service is temporarily unavailable. Please try again shortly.',
    'internal_error': 'An unexpected server error occurred. Please try again.',
  };

  static bool isFieldRoleAuthorized(Iterable<String> roles) {
    return roles.any(allowedFieldRoles.contains);
  }

  static String _normalizeAndValidateBaseUrl(String raw) {
    final trimmed = raw.trim().replaceFirst(RegExp(r'/+$'), '');
    final parsed = Uri.tryParse(trimmed);
    if (parsed == null ||
        parsed.scheme.toLowerCase() != 'https' ||
        parsed.host.isEmpty ||
        parsed.userInfo.isNotEmpty ||
        parsed.hasQuery ||
        parsed.hasFragment) {
      throw ArgumentError.value(
        raw,
        'baseUrl',
        'MobileApiService requires an explicit HTTPS baseUrl without credentials or query parameters.',
      );
    }
    return trimmed;
  }

  final String baseUrl;
  String? _authToken;
  String? _currentUsername;
  String? _currentUserId;
  List<String> _currentRoles = const [];
  int _sessionEpoch = 0;
  Future<void> _storageQueue = Future<void>.value();
  final http.Client _client;
  final bool _ownsClient;
  bool _isClosed = false;
  final SessionStorage? _sessionStorage;
  final LogoutTombstoneStore? _tombstoneStore;
  void Function()? onUnauthorized;

  MobileApiService({
    String baseUrl = 'https://localhost:7080',
    String? authToken,
    String? username,
    String? userId,
    List<String>? roles,
    http.Client? client,
    SessionStorage? sessionStorage,
    LogoutTombstoneStore? tombstoneStore,
    this.onUnauthorized,
  })  : baseUrl = _normalizeAndValidateBaseUrl(baseUrl),
        _authToken = authToken,
        _currentUsername = username,
        _currentUserId = userId,
        _currentRoles = roles != null
            ? List.unmodifiable(roles)
            : (authToken != null && authToken.isNotEmpty ? const ['Technician'] : const []),
        _client = client ?? http.Client(),
        _ownsClient = client == null,
        _sessionStorage = sessionStorage,
        _tombstoneStore = tombstoneStore;

  String? get authToken => _authToken;
  String? get currentUsername => _currentUsername;
  String? get currentUserId => _currentUserId;
  List<String> get currentRoles => _currentRoles;
  bool get isAuthenticated =>
      _authToken != null && _authToken!.isNotEmpty && isFieldRoleAuthorized(_currentRoles);
  bool get hasSessionStorage => _sessionStorage != null;
  int get sessionEpoch => _sessionEpoch;
  bool get isClosed => _isClosed;

  void setAuthSession(
    String? token, {
    String? username,
    String? userId,
    List<String> roles = const [],
  }) {
    _sessionEpoch++;
    _authToken = token;
    _currentUsername = username;
    _currentUserId = userId;
    _currentRoles = List.unmodifiable(roles);
  }

  /// Closes the underlying [http.Client] if and only if this service created and
  /// owns it. Caller-injected clients are never closed.
  void close() {
    if (_isClosed) return;
    _isClosed = true;
    if (_ownsClient) {
      _client.close();
    }
  }

  void dispose() => close();

  /// Generates a cryptographically random idempotency key (max 128 chars).
  static String generateIdempotencyKey({String prefix = 'insp'}) {
    final bytes = List<int>.generate(16, (_) => _secureRandom.nextInt(256));
    final hex = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
    final safePrefix = prefix.trim().isEmpty ? 'req' : prefix.trim();
    final key = '$safePrefix-$hex';
    return key.length > 128 ? key.substring(0, 128) : key;
  }

  Map<String, String> _buildHeaders({bool includeAuth = true, String? tokenOverride}) {
    final headers = <String, String>{
      HttpHeaders.acceptHeader: 'application/json',
      HttpHeaders.contentTypeHeader: 'application/json',
    };
    final effectiveToken = tokenOverride ?? _authToken;
    if (includeAuth && effectiveToken != null && effectiveToken.isNotEmpty) {
      headers[HttpHeaders.authorizationHeader] = 'Bearer $effectiveToken';
    }
    return headers;
  }

  String _sanitizeMessage(String raw, {int maxLength = 220}) {
    var cleaned = raw
        .replaceAll(_scriptStyleTagRegex, ' ')
        .replaceAll(_htmlTagRegex, ' ')
        .replaceAll(_controlCharRegex, ' ')
        .replaceAll(_bearerTokenRegex, 'Bearer [redacted]');
    final activeToken = _authToken;
    if (activeToken != null && activeToken.length >= 8) {
      cleaned = cleaned.replaceAll(activeToken, '[redacted]');
    }
    cleaned = cleaned.replaceAll(_whitespaceRegex, ' ').trim();
    if (cleaned.length <= maxLength) return cleaned;
    return '${cleaned.substring(0, maxLength - 3)}...';
  }

  String? _sanitizeCode(Object? raw) {
    if (raw is! String) return null;
    final trimmed = raw.trim();
    if (_safeCodeRegex.hasMatch(trimmed)) return trimmed;
    return null;
  }

  String? _sanitizeCorrelationId(Object? raw) {
    if (raw is! String) return null;
    final trimmed = raw.trim();
    if (_safeCorrelationIdRegex.hasMatch(trimmed)) return trimmed;
    return null;
  }

  Future<http.Response> _send(
    Future<http.Response> Function() requestFn, {
    required Duration timeout,
    required String networkErrorMessage,
  }) async {
    try {
      return await requestFn().timeout(timeout);
    } on TimeoutException {
      throw ApiException(
        504,
        'Gateway Timeout',
        'Request timed out after ${timeout.inSeconds} seconds.',
        'timeout',
      );
    } on SocketException {
      throw ApiException(
        503,
        'Network Unavailable',
        '$networkErrorMessage. Check network connectivity and try again.',
        'network_error',
      );
    } on http.ClientException {
      throw ApiException(
        503,
        'Connection Failed',
        '$networkErrorMessage. Unable to complete the request.',
        'client_error',
      );
    }
  }

  Future<ApiException> _buildProblemException(
    http.Response response, {
    required String fallbackTitle,
    String? fallbackDetail,
    required String fallbackCode,
    bool revokeSessionOn401 = true,
    int? requestEpoch,
  }) async {
    if (response.statusCode == 401 &&
        revokeSessionOn401 &&
        (requestEpoch == null || requestEpoch == _sessionEpoch)) {
      final clearedEpoch = await _clearSessionState(expectedEpoch: requestEpoch);
      if (clearedEpoch != null && _sessionEpoch == clearedEpoch) {
        onUnauthorized?.call();
      }
    }

    String title = fallbackTitle;
    String? detail = fallbackDetail;
    String code = fallbackCode;

    switch (response.statusCode) {
      case 400:
        detail ??= 'The request could not be processed.';
      case 401:
        if (revokeSessionOn401) {
          title = 'Session Expired';
          detail = 'Please re-authenticate your technician session.';
          code = 'unauthenticated';
        }
      case 403:
        title = 'Access Forbidden';
        detail = 'You do not have permission for this operation.';
        code = 'forbidden';
      case 404:
        title = 'Record Not Found';
        detail = 'Record absent or outside your resource scope.';
        code = 'not_found';
      case 409:
        title = 'Conflict';
        detail ??= 'This action conflicts with the current record state.';
      case 412:
        title = 'Precondition Failed';
        detail ??= 'Record was updated by another user. Reload and try again.';
      case 428:
        title = 'Precondition Required';
        detail ??= 'Record version is required. Reload and try again.';
      case 429:
        title = 'Too Many Requests';
        detail = 'Too many requests. Please wait a moment and try again.';
        code = 'rate_limited';
      default:
        if (response.statusCode >= 500) {
          title = response.statusCode == 503 || response.statusCode == 502 || response.statusCode == 504
              ? 'Service Unavailable'
              : 'Server Error';
          detail ??= 'The service encountered an error. Please try again shortly.';
        }
    }

    String? correlationId = _sanitizeCorrelationId(response.headers['x-correlation-id']);

    final body = response.body.trim();
    if (body.isNotEmpty && body.startsWith('{')) {
      try {
        final decoded = jsonDecode(body);
        if (decoded is Map<String, dynamic>) {
          final parsedCode = _sanitizeCode(decoded['code']);
          if (parsedCode != null) {
            code = parsedCode;
            final knownMessage = _knownProblemMessages[parsedCode];
            if (knownMessage != null) {
              detail = knownMessage;
            }
          }

          final parsedCorrelationId = _sanitizeCorrelationId(decoded['correlationId']);
          if (parsedCorrelationId != null) {
            correlationId = parsedCorrelationId;
          }

          final rawTitle = decoded['title'];
          if (rawTitle is String) {
            final safeTitle = _sanitizeMessage(rawTitle, maxLength: 100);
            if (safeTitle.isNotEmpty) {
              title = safeTitle;
            }
          }

          final rawDetail = decoded['detail'];
          if (rawDetail is String) {
            final safeDetail = _sanitizeMessage(rawDetail, maxLength: 220);
            if (safeDetail.isNotEmpty) {
              detail = safeDetail;
            }
          }
        }
      } catch (_) {
        // Never leak raw HTML, stack traces, or malformed response bodies.
      }
    }

    detail ??= _knownProblemMessages[code] ?? 'Request failed (HTTP ${response.statusCode}).';

    return ApiException(
      response.statusCode,
      _sanitizeMessage(title, maxLength: 100),
      _sanitizeMessage(detail, maxLength: 220),
      code,
      correlationId,
    );
  }

  Map<String, dynamic> _decodeJsonObject(http.Response response, String context) {
    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map<String, dynamic>) {
        return decoded;
      }
    } catch (_) {
      // Fall through to sanitized exception without FormatException internals.
    }
    throw ApiException(
      500,
      'Malformed Response',
      'The server returned an unreadable $context response.',
      'malformed_json',
    );
  }
}
