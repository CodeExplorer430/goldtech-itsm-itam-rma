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

class MobileApiService {
  static final RegExp _qrTokenRegex = RegExp(r'^[0-9a-fA-F]{64}$');
  static final Random _secureRandom = Random.secure();

  final String baseUrl;
  String? _authToken;
  String? _currentUsername;
  final http.Client _client;
  final SessionStorage? _sessionStorage;
  void Function()? onUnauthorized;

  MobileApiService({
    this.baseUrl = 'https://localhost:7080',
    String? authToken,
    String? username,
    http.Client? client,
    SessionStorage? sessionStorage,
    this.onUnauthorized,
  })  : _authToken = authToken,
        _currentUsername = username,
        _client = client ?? http.Client(),
        _sessionStorage = sessionStorage {
    final parsed = Uri.tryParse(baseUrl);
    if (parsed == null || parsed.scheme.toLowerCase() != 'https' || parsed.host.isEmpty) {
      throw ArgumentError.value(baseUrl, 'baseUrl', 'MobileApiService requires an explicit HTTPS baseUrl.');
    }
  }

  String? get authToken => _authToken;
  String? get currentUsername => _currentUsername;
  bool get isAuthenticated => _authToken != null && _authToken!.isNotEmpty;
  bool get hasSessionStorage => _sessionStorage != null;

  void setAuthSession(String? token, {String? username}) {
    _authToken = token;
    _currentUsername = username;
  }

  /// Generates a cryptographically random idempotency key (max 128 chars).
  static String generateIdempotencyKey({String prefix = 'insp'}) {
    final bytes = List<int>.generate(16, (_) => _secureRandom.nextInt(256));
    final hex = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
    final safePrefix = prefix.trim().isEmpty ? 'req' : prefix.trim();
    final key = '$safePrefix-$hex';
    return key.length > 128 ? key.substring(0, 128) : key;
  }

  /// Restores a previously persisted session token from secure storage.
  /// Returns true only when a non-empty token is recovered.
  Future<bool> restoreSession() async {
    if (_sessionStorage == null) return false;
    try {
      final session = await _sessionStorage.readSession();
      final token = session.token?.trim();
      if (token != null && token.isNotEmpty) {
        _authToken = token;
        _currentUsername = session.username;
        return true;
      }
    } catch (_) {
      // Fail closed if secure storage is corrupted or inaccessible.
    }
    _authToken = null;
    _currentUsername = null;
    return false;
  }

  Future<void> _clearSession() async {
    _authToken = null;
    _currentUsername = null;
    try {
      await _sessionStorage?.clearSession();
    } catch (_) {
      // Do not mask API errors with storage cleanup errors.
    }
  }

  Map<String, String> _buildHeaders({bool includeAuth = true}) {
    final headers = <String, String>{
      HttpHeaders.acceptHeader: 'application/json',
      HttpHeaders.contentTypeHeader: 'application/json',
    };
    if (includeAuth && _authToken != null && _authToken!.isNotEmpty) {
      headers[HttpHeaders.authorizationHeader] = 'Bearer $_authToken';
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
  }) async {
    if (response.statusCode == 401 && revokeSessionOn401) {
      await _clearSession();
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

  /// Authenticates native technician session via POST /api/v1/auth/login.
  /// Requests opaque Bearer token (useCookies: false).
  Future<Map<String, dynamic>> login(String username, String password) async {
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

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'login');
      final token = data['accessToken'] as String?;
      if (token != null && token.isNotEmpty) {
        _authToken = token;
        _currentUsername = trimmedUsername;
        try {
          await _sessionStorage?.writeSession(token: token, username: trimmedUsername);
        } catch (_) {
          // Keep in-memory session active if secure storage write fails.
        }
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
    final uri = Uri.parse('$baseUrl/api/v1/auth/me');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 8),
      networkErrorMessage: 'Cannot verify session',
    );

    if (response.statusCode == 200) {
      return _decodeJsonObject(response, 'auth/me');
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Identity Verification Error',
      fallbackCode: 'me_error',
    );
  }

  /// Revokes active session via POST /api/v1/auth/logout.
  Future<void> logout() async {
    final uri = Uri.parse('$baseUrl/api/v1/auth/logout');
    final response = await _send(
      () => _client.post(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 6),
      networkErrorMessage: 'Cannot reach authentication server to revoke session',
    );

    if (response.statusCode == 204 || response.statusCode == 200 || response.statusCode == 401) {
      await _clearSession();
      return;
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Logout Error',
      fallbackCode: 'logout_error',
      revokeSessionOn401: false,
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
    );
  }

  /// Fetches technician-scoped assigned assets from `GET /api/v1/assets?limit=25`
  /// and maps persisted `AssetView` entries into field tasks.
  Future<List<FieldTaskModel>> getFieldTasks() async {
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
    );
  }

  /// Fetches immutable physical inspection records from `GET /api/v1/assets/{id}/inspections?limit=25`.
  Future<List<AssetInspection>> getAssetInspections(String assetId) async {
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
    );
  }

  /// Fetches immutable asset audit history from `GET /api/v1/assets/{id}/history?limit=25`.
  Future<List<AssetHistoryEntry>> getAssetHistory(String assetId) async {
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
    );
  }

  /// Submits technician inspection observations via `POST /api/v1/assets/{id}/inspections`.
  /// Uses caller-supplied stable [idempotencyKey] across retries when provided.
  Future<AssetModel?> submitInspection(
    InspectionSubmission submission, {
    String? idempotencyKey,
  }) async {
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
    );
  }
}
