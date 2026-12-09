import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';
import 'package:http/http.dart' as http;
import '../models/asset_model.dart';
import '../models/field_task_model.dart';
import '../models/inspection_model.dart';
import 'session_storage.dart';

export 'session_storage.dart';

class ApiException implements Exception {
  final int statusCode;
  final String title;
  final String? detail;
  final String? code;

  const ApiException(this.statusCode, this.title, [this.detail, this.code]);

  @override
  String toString() {
    if (detail != null && detail!.isNotEmpty) {
      return '$title: $detail (HTTP $statusCode)';
    }
    return '$title (HTTP $statusCode)';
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

class MobileApiService {
  static final RegExp _qrTokenRegex = RegExp(r'^[0-9a-fA-F]{64}$');
  static final Random _secureRandom = Random.secure();
  static const Set<String> allowedFieldRoles = {'Technician', 'Supervisor'};

  static bool isFieldRoleAuthorized(Iterable<String> roles) {
    return roles.any(allowedFieldRoles.contains);
  }

  final String baseUrl;
  String? _authToken;
  String? _currentUsername;
  List<String> _currentRoles = const [];
  int _sessionEpoch = 0;
  Future<void> _storageQueue = Future<void>.value();
  final http.Client _client;
  final SessionStorage? _sessionStorage;
  void Function()? onUnauthorized;

  MobileApiService({
    this.baseUrl = 'https://localhost:7080',
    String? authToken,
    String? username,
    List<String>? roles,
    http.Client? client,
    SessionStorage? sessionStorage,
    this.onUnauthorized,
  })  : _authToken = authToken,
        _currentUsername = username,
        _currentRoles = roles != null
            ? List.unmodifiable(roles)
            : (authToken != null && authToken.isNotEmpty ? const ['Technician'] : const []),
        _client = client ?? http.Client(),
        _sessionStorage = sessionStorage {
    final parsed = Uri.tryParse(baseUrl);
    if (parsed == null || parsed.scheme.toLowerCase() != 'https' || parsed.host.isEmpty) {
      throw ArgumentError.value(baseUrl, 'baseUrl', 'MobileApiService requires an explicit HTTPS baseUrl.');
    }
  }

  String? get authToken => _authToken;
  String? get currentUsername => _currentUsername;
  List<String> get currentRoles => _currentRoles;
  bool get isAuthenticated =>
      _authToken != null && _authToken!.isNotEmpty && isFieldRoleAuthorized(_currentRoles);
  bool get hasSessionStorage => _sessionStorage != null;

  void setAuthSession(String? token, {String? username, List<String> roles = const []}) {
    _sessionEpoch++;
    _authToken = token;
    _currentUsername = username;
    _currentRoles = List.unmodifiable(roles);
  }

  /// Generates a cryptographically random idempotency key (max 128 chars).
  static String generateIdempotencyKey({String prefix = 'insp'}) {
    final bytes = List<int>.generate(16, (_) => _secureRandom.nextInt(256));
    final hex = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
    final safePrefix = prefix.trim().isEmpty ? 'req' : prefix.trim();
    final key = '$safePrefix-$hex';
    return key.length > 128 ? key.substring(0, 128) : key;
  }

  Future<T> _withStorageLock<T>(Future<T> Function() fn) {
    final prev = _storageQueue;
    final completer = Completer<void>();
    _storageQueue = completer.future;
    return prev.then((_) => fn()).whenComplete(completer.complete);
  }

  /// Restores a previously persisted session token from secure storage and
  /// verifies it against `GET /api/v1/auth/me` before opening a session.
  /// Fails closed on any error, missing/disallowed role, or concurrent change.
  Future<SessionRestoreResult> restoreVerifiedSession() async {
    final epoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentRoles = const [];

    if (_sessionStorage == null) {
      return const SessionRestoreResult(SessionRestoreStatus.noSession);
    }

    late final ({String? token, String? username}) stored;
    try {
      stored = await _withStorageLock(() => _sessionStorage.readSession());
    } catch (_) {
      if (epoch != _sessionEpoch) {
        return const SessionRestoreResult(SessionRestoreStatus.superseded);
      }
      await _clearSessionState(expectedEpoch: epoch);
      return const SessionRestoreResult(
        SessionRestoreStatus.invalidResponse,
        'Saved session could not be read. Please sign in again.',
      );
    }

    if (epoch != _sessionEpoch) {
      return const SessionRestoreResult(SessionRestoreStatus.superseded);
    }

    final token = stored.token?.trim();
    if (token == null || token.isEmpty) {
      if (stored.username != null && stored.username!.isNotEmpty) {
        await _clearSessionState(expectedEpoch: epoch);
      }
      return const SessionRestoreResult(SessionRestoreStatus.noSession);
    }

    try {
      final roles = await _verifyFieldTokenWithMe(token, epoch);
      _authToken = token;
      _currentUsername = stored.username;
      _currentRoles = List.unmodifiable(roles);
      return const SessionRestoreResult(SessionRestoreStatus.authenticated);
    } on ApiException catch (e) {
      if (epoch != _sessionEpoch || e.code == 'session_superseded') {
        return const SessionRestoreResult(SessionRestoreStatus.superseded);
      }
      await _clearSessionState(expectedEpoch: epoch);
      if (e.statusCode == 401) {
        return const SessionRestoreResult(
          SessionRestoreStatus.revoked,
          'Previous session expired or was revoked. Please sign in again.',
        );
      }
      if (e.statusCode == 403 || e.code == 'forbidden_role') {
        return const SessionRestoreResult(
          SessionRestoreStatus.unauthorizedRole,
          'Access denied: Technician role is required to operate this field terminal.',
        );
      }
      if (e.code == 'malformed_json') {
        return const SessionRestoreResult(
          SessionRestoreStatus.invalidResponse,
          'Saved session could not be verified due to an invalid server response. Please sign in again.',
        );
      }
      return const SessionRestoreResult(
        SessionRestoreStatus.serverUnavailable,
        'Could not verify your saved session because the server is unavailable. Please sign in again.',
      );
    } catch (_) {
      if (epoch != _sessionEpoch) {
        return const SessionRestoreResult(SessionRestoreStatus.superseded);
      }
      await _clearSessionState(expectedEpoch: epoch);
      return const SessionRestoreResult(
        SessionRestoreStatus.serverUnavailable,
        'Could not verify your saved session. Please sign in again.',
      );
    }
  }

  /// Restores a previously persisted session token from secure storage and
  /// validates it via `/api/v1/auth/me`. Returns true only when verified.
  Future<bool> restoreSession() async {
    final result = await restoreVerifiedSession();
    return result.isAuthenticated;
  }

  Future<void> _clearSessionState({int? expectedEpoch}) async {
    if (expectedEpoch != null && expectedEpoch != _sessionEpoch) {
      return;
    }
    final clearEpoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentRoles = const [];
    final storage = _sessionStorage;
    if (storage == null) return;
    await _withStorageLock(() async {
      if (clearEpoch != _sessionEpoch) return;
      try {
        await storage.clearSession();
      } catch (_) {
        // Do not mask API errors with storage cleanup errors.
      }
    });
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
    } on SocketException catch (e) {
      throw ApiException(
        503,
        'Network Unavailable',
        '$networkErrorMessage: ${e.message}',
        'network_error',
      );
    } on http.ClientException catch (e) {
      throw ApiException(
        503,
        'Connection Failed',
        e.message,
        'client_error',
      );
    }
  }

  Future<ApiException> _buildProblemException(
    http.Response response, {
    required String fallbackTitle,
    required String fallbackCode,
    bool revokeSessionOn401 = true,
    int? requestEpoch,
  }) async {
    if (response.statusCode == 401 &&
        revokeSessionOn401 &&
        (requestEpoch == null || requestEpoch == _sessionEpoch)) {
      await _clearSessionState(expectedEpoch: requestEpoch);
      onUnauthorized?.call();
    }

    String title = fallbackTitle;
    String? detail;
    String code = fallbackCode;

    switch (response.statusCode) {
      case 401:
        title = 'Session Expired';
        detail = 'Please re-authenticate your technician session.';
        code = 'unauthenticated';
      case 403:
        title = 'Access Forbidden';
        detail = 'You do not have permission for this operation.';
        code = 'forbidden';
      case 404:
        title = 'Record Not Found';
        detail = 'Record absent or outside your resource scope.';
        code = 'not_found';
    }

    final body = response.body.trim();
    if (body.isNotEmpty) {
      try {
        final decoded = jsonDecode(body);
        if (decoded is Map<String, dynamic>) {
          final parsedTitle = decoded['title'];
          final parsedDetail = decoded['detail'];
          final parsedCode = decoded['code'];

          if (parsedTitle is String && parsedTitle.trim().isNotEmpty) {
            title = parsedTitle.trim();
          }
          if (parsedDetail is String && parsedDetail.trim().isNotEmpty) {
            detail = parsedDetail.trim();
          }
          if (parsedCode is String && parsedCode.trim().isNotEmpty) {
            code = parsedCode.trim();
          }
        } else {
          detail ??= body;
        }
      } catch (_) {
        detail ??= body;
      }
    }

    return ApiException(response.statusCode, title, detail, code);
  }

  Map<String, dynamic> _decodeJsonObject(http.Response response, String context) {
    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map<String, dynamic>) {
        return decoded;
      }
      throw FormatException('Expected JSON object for $context');
    } catch (e) {
      throw ApiException(500, 'Malformed Response', 'Invalid JSON for $context: $e', 'malformed_json');
    }
  }

  ({String id, List<String> roles}) _parseAndValidateMe(http.Response response) {
    final data = _decodeJsonObject(response, 'auth/me');
    final id = data['id'];
    if (id is! String || id.trim().isEmpty) {
      throw const ApiException(
        500,
        'Malformed Response',
        'Identity payload is missing a valid id.',
        'malformed_json',
      );
    }
    final rawRoles = data['roles'];
    if (rawRoles is! List<dynamic>) {
      throw const ApiException(
        500,
        'Malformed Response',
        'Identity payload is missing a valid roles array.',
        'malformed_json',
      );
    }
    final roles = <String>[];
    for (final entry in rawRoles) {
      if (entry is! String || entry.trim().isEmpty) {
        throw const ApiException(
          500,
          'Malformed Response',
          'Identity payload contains an invalid role entry.',
          'malformed_json',
        );
      }
      roles.add(entry.trim());
    }
    return (id: id.trim(), roles: roles);
  }

  Future<void> _bestEffortRevokeToken(String token) async {
    try {
      final uri = Uri.parse('$baseUrl/api/v1/auth/logout');
      await _send(
        () => _client.post(
          uri,
          headers: _buildHeaders(tokenOverride: token),
        ),
        timeout: const Duration(seconds: 4),
        networkErrorMessage: 'Cannot reach authentication server to revoke session',
      );
    } catch (_) {
      // Best-effort revocation must never block local session cleanup.
    }
  }

  Future<List<String>> _verifyFieldTokenWithMe(
    String token,
    int epoch, {
    bool revokeOnSuperseded = false,
  }) async {
    const superseded = ApiException(
      409,
      'Session Superseded',
      'Session action was superseded by a newer session state.',
      'session_superseded',
    );
    final uri = Uri.parse('$baseUrl/api/v1/auth/me');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders(tokenOverride: token)),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot verify session',
    );

    if (epoch != _sessionEpoch) {
      if (revokeOnSuperseded) await _bestEffortRevokeToken(token);
      throw superseded;
    }

    if (response.statusCode != 200) {
      throw await _buildProblemException(
        response,
        fallbackTitle: 'Identity Verification Error',
        fallbackCode: 'me_error',
        revokeSessionOn401: false,
      );
    }

    final parsed = _parseAndValidateMe(response);
    if (!isFieldRoleAuthorized(parsed.roles)) {
      await _bestEffortRevokeToken(token);
      if (epoch != _sessionEpoch) throw superseded;
      throw const ApiException(
        403,
        'Access Denied',
        'Access denied: Technician role is required to operate this field terminal.',
        'forbidden_role',
      );
    }

    if (epoch != _sessionEpoch) {
      if (revokeOnSuperseded) await _bestEffortRevokeToken(token);
      throw superseded;
    }

    return parsed.roles;
  }

  /// Authenticates native technician session via POST /api/v1/auth/login,
  /// verifies Technician/Supervisor role via GET /api/v1/auth/me, and only
  /// then persists the token to secure storage.
  Future<Map<String, dynamic>> login(String username, String password) async {
    final epoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentRoles = const [];

    final uri = Uri.parse('$baseUrl/api/v1/auth/login');
    final trimmedUsername = username.trim();

    final response = await _send(
      () => _client.post(
        uri,
        headers: _buildHeaders(includeAuth: false),
        body: jsonEncode({
          'username': trimmedUsername,
          'password': password,
          'useCookies': false,
        }),
      ),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot connect to authentication service',
    );

    if (epoch != _sessionEpoch) {
      throw const ApiException(
        409,
        'Session Superseded',
        'Login was superseded by a newer session action.',
        'session_superseded',
      );
    }

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'login');
      final token = data['accessToken'];
      if (token is! String || token.trim().isEmpty) {
        throw const ApiException(
          500,
          'Malformed Response',
          'Login response is missing a valid accessToken.',
          'malformed_json',
        );
      }
      final cleanToken = token.trim();

      late final List<String> roles;
      try {
        roles = await _verifyFieldTokenWithMe(
          cleanToken,
          epoch,
          revokeOnSuperseded: true,
        );
      } catch (_) {
        if (epoch == _sessionEpoch) {
          await _clearSessionState(expectedEpoch: epoch);
        }
        rethrow;
      }

      _authToken = cleanToken;
      _currentUsername = trimmedUsername;
      _currentRoles = List.unmodifiable(roles);

      final storage = _sessionStorage;
      if (storage != null) {
        await _withStorageLock(() async {
          if (epoch != _sessionEpoch) return;
          try {
            await storage.writeSession(token: cleanToken, username: trimmedUsername);
          } catch (_) {
            // Keep verified in-memory session active if secure storage write fails.
          }
        });
      }
      return data;
    }

    if (response.statusCode == 401) {
      throw await _buildProblemException(
        response,
        fallbackTitle: 'Invalid Credentials',
        fallbackCode: 'invalid_credentials',
        revokeSessionOn401: false,
      );
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Authentication Error',
      fallbackCode: 'auth_error',
      revokeSessionOn401: false,
    );
  }

  /// Verifies current identity and technician role via GET /api/v1/auth/me.
  Future<Map<String, dynamic>> getMe() async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/auth/me');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot verify session',
    );

    if (response.statusCode == 200) {
      final parsed = _parseAndValidateMe(response);
      if (requestEpoch == _sessionEpoch) {
        _currentRoles = List.unmodifiable(parsed.roles);
      }
      return _decodeJsonObject(response, 'auth/me');
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Identity Verification Error',
      fallbackCode: 'me_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Revokes active session via POST /api/v1/auth/logout.
  Future<void> logout() async {
    final token = _authToken;
    final epoch = ++_sessionEpoch;

    if (token == null || token.isEmpty) {
      await _clearSessionState(expectedEpoch: epoch);
      return;
    }

    final uri = Uri.parse('$baseUrl/api/v1/auth/logout');
    final response = await _send(
      () => _client.post(uri, headers: _buildHeaders(tokenOverride: token)),
      timeout: const Duration(seconds: 6),
      networkErrorMessage: 'Cannot reach authentication server to revoke session',
    );

    if (response.statusCode == 204 || response.statusCode == 200 || response.statusCode == 401) {
      await _clearSessionState(expectedEpoch: epoch);
      return;
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Logout Error',
      fallbackCode: 'logout_error',
      revokeSessionOn401: false,
      requestEpoch: epoch,
    );
  }

  /// Validates a 64-character hex QR token (optionally unwrapped from `gtq://asset/`)
  /// and resolves the asset through `GET /api/v1/assets/qr/{token}`.
  Future<AssetModel> lookupAssetByQrToken(String token) async {
    final trimmed = token.trim();
    final cleanToken = trimmed.startsWith('gtq://asset/')
        ? trimmed.substring('gtq://asset/'.length)
        : trimmed;

    if (!_qrTokenRegex.hasMatch(cleanToken)) {
      throw const ApiException(
        400,
        'Invalid QR Format',
        'The scanned QR code must be a 64-character hexadecimal asset token.',
        'invalid_qr',
      );
    }

    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/qr/${Uri.encodeComponent(cleanToken)}');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot connect to backend service',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'asset lookup');
      try {
        return AssetModel.fromJson(data);
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Invalid AssetView payload: $e', 'malformed_json');
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset Lookup Failed',
      fallbackCode: 'lookup_failed',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches technician-scoped assigned assets from `GET /api/v1/assets?limit=25`
  /// and maps persisted `AssetView` entries into field tasks.
  Future<List<FieldTaskModel>> getFieldTasks() async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets?limit=25');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot reach asset service',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'assets page');
      final items = data['items'];
      if (items is! List<dynamic>) {
        throw const ApiException(500, 'Malformed Response', 'AssetPage is missing items array.', 'malformed_json');
      }
      try {
        return items
            .map((e) => FieldTaskModel.fromAsset(AssetModel.fromJson(e as Map<String, dynamic>)))
            .toList();
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Invalid AssetView item in list: $e', 'malformed_json');
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset Queue Error',
      fallbackCode: 'asset_list_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches immutable physical inspection records from `GET /api/v1/assets/{id}/inspections?limit=25`.
  Future<List<AssetInspection>> getAssetInspections(String assetId) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(assetId)}/inspections?limit=25');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot load inspection history',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'inspections page');
      final items = data['items'];
      if (items is! List<dynamic>) {
        throw const ApiException(500, 'Malformed Response', 'InspectionPage is missing items array.', 'malformed_json');
      }
      try {
        return items.map((e) => AssetInspection.fromJson(e as Map<String, dynamic>)).toList();
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Invalid AssetInspection item: $e', 'malformed_json');
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Inspection History Error',
      fallbackCode: 'inspections_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches immutable asset audit history from `GET /api/v1/assets/{id}/history?limit=25`.
  Future<List<AssetHistoryEntry>> getAssetHistory(String assetId) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(assetId)}/history?limit=25');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot load asset history',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'history page');
      final items = data['items'];
      if (items is! List<dynamic>) {
        throw const ApiException(500, 'Malformed Response', 'AssetHistoryPage is missing items array.', 'malformed_json');
      }
      try {
        return items.map((e) => AssetHistoryEntry.fromJson(e as Map<String, dynamic>)).toList();
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Invalid AssetHistory item: $e', 'malformed_json');
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset History Error',
      fallbackCode: 'history_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Submits technician inspection observations via `POST /api/v1/assets/{id}/inspections`.
  /// Uses caller-supplied stable [idempotencyKey] across retries when provided.
  Future<AssetModel?> submitInspection(
    InspectionSubmission submission, {
    String? idempotencyKey,
  }) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(submission.assetId)}/inspections');
    final trimmedKey = idempotencyKey?.trim();
    final effectiveKey = (trimmedKey != null && trimmedKey.isNotEmpty)
        ? (trimmedKey.length > 128 ? trimmedKey.substring(0, 128) : trimmedKey)
        : generateIdempotencyKey(prefix: 'insp');

    final headers = _buildHeaders();
    headers['Idempotency-Key'] = effectiveKey;
    headers['If-Match'] = '"${submission.version}"';

    final response = await _send(
      () => _client.post(
        uri,
        headers: headers,
        body: jsonEncode(submission.toApiJson()),
      ),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot submit inspection',
    );

    if (response.statusCode == 200 || response.statusCode == 201) {
      if (response.body.trim().isEmpty) return null;
      try {
        final decoded = jsonDecode(response.body);
        if (decoded is Map<String, dynamic> && decoded.containsKey('id') && decoded.containsKey('serviceTag')) {
          return AssetModel.fromJson(decoded);
        }
      } catch (_) {
        // Non-AssetView 200/201 body is still treated as accepted if HTTP succeeded.
      }
      return null;
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Inspection Submission Failed',
      fallbackCode: 'submission_failed',
      requestEpoch: requestEpoch,
    );
  }
}
