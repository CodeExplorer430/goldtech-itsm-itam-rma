import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:http/http.dart' as http;
import '../models/asset_model.dart';
import '../models/field_task_model.dart';
import '../models/inspection_model.dart';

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
  final String baseUrl;
  String? _authToken;
  String? _currentUsername;
  final http.Client _client;

  MobileApiService({
    this.baseUrl = 'https://localhost:7080',
    String? authToken,
    String? username,
    http.Client? client,
  })  : _authToken = authToken,
        _currentUsername = username,
        _client = client ?? http.Client();

  String? get authToken => _authToken;
  String? get currentUsername => _currentUsername;
  bool get isAuthenticated => _authToken != null && _authToken!.isNotEmpty;

  void setAuthSession(String? token, {String? username}) {
    _authToken = token;
    _currentUsername = username;
  }

  Map<String, String> _buildHeaders() {
    final headers = {
      HttpHeaders.acceptHeader: 'application/json',
      HttpHeaders.contentTypeHeader: 'application/json',
    };
    if (_authToken != null && _authToken!.isNotEmpty) {
      headers[HttpHeaders.authorizationHeader] = 'Bearer $_authToken';
    }
    return headers;
  }

  /// Authenticates native technician session via POST /api/v1/auth/login.
  /// Requests opaque Bearer token (useCookies: false).
  Future<Map<String, dynamic>> login(String username, String password) async {
    final uri = Uri.parse('$baseUrl/api/v1/auth/login');
    http.Response response;

    try {
      response = await _client
          .post(
            uri,
            headers: {
              HttpHeaders.acceptHeader: 'application/json',
              HttpHeaders.contentTypeHeader: 'application/json',
            },
            body: jsonEncode({
              'username': username.trim(),
              'password': password,
              'useCookies': false,
            }),
          )
          .timeout(const Duration(seconds: 8));
    } on TimeoutException {
      throw const ApiException(504, 'Gateway Timeout', 'Login timed out after 8 seconds.', 'timeout');
    } on SocketException catch (e) {
      throw ApiException(503, 'Network Unavailable', 'Cannot connect to authentication service: ${e.message}', 'network_error');
    } on http.ClientException catch (e) {
      throw ApiException(503, 'Connection Failed', e.message, 'client_error');
    }

    if (response.statusCode == 200) {
      try {
        final data = jsonDecode(response.body) as Map<String, dynamic>;
        final token = data['accessToken'] as String?;
        if (token != null && token.isNotEmpty) {
          _authToken = token;
          _currentUsername = username.trim();
        }
        return data;
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Invalid login JSON: $e', 'malformed_json');
      }
    } else if (response.statusCode == 401) {
      throw const ApiException(401, 'Invalid Credentials', 'The username or password entered is incorrect.', 'invalid_credentials');
    } else if (response.statusCode == 403) {
      throw const ApiException(403, 'Account Locked', 'Account is disabled or locked. Contact supervisor.', 'account_locked');
    } else {
      throw ApiException(response.statusCode, 'Authentication Error', response.body, 'auth_error');
    }
  }

  /// Verifies current identity and technician role via GET /api/v1/auth/me.
  Future<Map<String, dynamic>> getMe() async {
    final uri = Uri.parse('$baseUrl/api/v1/auth/me');
    http.Response response;

    try {
      response = await _client.get(uri, headers: _buildHeaders()).timeout(const Duration(seconds: 8));
    } on TimeoutException {
      throw const ApiException(504, 'Gateway Timeout', 'Identity check timed out.', 'timeout');
    } on SocketException catch (e) {
      throw ApiException(503, 'Network Unavailable', 'Cannot verify session: ${e.message}', 'network_error');
    } on http.ClientException catch (e) {
      throw ApiException(503, 'Connection Failed', e.message, 'client_error');
    }

    if (response.statusCode == 200) {
      try {
        return jsonDecode(response.body) as Map<String, dynamic>;
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Invalid identity response: $e', 'malformed_json');
      }
    } else if (response.statusCode == 401) {
      _authToken = null;
      throw const ApiException(401, 'Session Expired', 'Session has expired. Please sign in again.', 'unauthenticated');
    } else {
      throw ApiException(response.statusCode, 'Identity Verification Error', response.body, 'me_error');
    }
  }

  /// Revokes active session via POST /api/v1/auth/logout.
  Future<void> logout() async {
    final uri = Uri.parse('$baseUrl/api/v1/auth/logout');

    try {
      await _client.post(uri, headers: _buildHeaders()).timeout(const Duration(seconds: 6));
      _authToken = null;
      _currentUsername = null;
    } on TimeoutException {
      throw const ApiException(504, 'Gateway Timeout', 'Logout timed out after 6 seconds.', 'timeout');
    } on SocketException catch (e) {
      throw ApiException(503, 'Network Unavailable', 'Cannot reach authentication server to revoke session: ${e.message}', 'network_error');
    } on http.ClientException catch (e) {
      throw ApiException(503, 'Connection Failed', 'Logout failed: ${e.message}', 'client_error');
    }
  }

  /// Resolves an opaque QR token (e.g. gtq_v1_00000000-0000-0000-0000-000000000001) through backend GET /api/v1/assets/qr/{token}.
  /// Fails closed: Never returns fabricated data on network failure.
  Future<AssetModel> lookupAssetByQrToken(String token) async {
    final cleanToken = token.startsWith('gtq://asset/') ? token.replaceFirst('gtq://asset/', '') : token;

    if (!cleanToken.startsWith('gtq_v1_')) {
      throw const ApiException(
        400,
        'Invalid QR Format',
        'The scanned QR code is not a valid Goldtech asset token.',
        'invalid_qr',
      );
    }

    final uri = Uri.parse('$baseUrl/api/v1/assets/qr/${Uri.encodeComponent(cleanToken)}');
    http.Response response;

    try {
      response = await _client.get(uri, headers: _buildHeaders()).timeout(const Duration(seconds: 8));
    } on TimeoutException {
      throw const ApiException(504, 'Gateway Timeout', 'Request timed out after 8 seconds.', 'timeout');
    } on SocketException catch (e) {
      throw ApiException(503, 'Network Unavailable', 'Cannot connect to backend service: ${e.message}', 'network_error');
    } on http.ClientException catch (e) {
      throw ApiException(503, 'Connection Failed', e.message, 'client_error');
    }

    if (response.statusCode == 200) {
      try {
        final data = jsonDecode(response.body) as Map<String, dynamic>;
        return AssetModel.fromJson(data);
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Server returned invalid JSON: $e', 'malformed_json');
      }
    } else if (response.statusCode == 404) {
      throw const ApiException(404, 'Asset Not Found', 'No registered equipment matches this token.', 'not_found');
    } else if (response.statusCode == 401) {
      throw const ApiException(401, 'Session Expired', 'Please re-authenticate your technician session.', 'unauthenticated');
    } else if (response.statusCode == 403) {
      throw const ApiException(403, 'Access Forbidden', 'You do not have permission to inspect this asset.', 'forbidden');
    } else {
      throw ApiException(response.statusCode, 'Server Error', response.body, 'server_error');
    }
  }

  /// Submits technician inspection checklist and observations via POST /api/v1/assets/{id}/inspections.
  /// Fails closed: Never reports success unless backend responds with 200/201.
  Future<void> submitInspection(InspectionSubmission submission) async {
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(submission.assetId)}/inspections');
    final idempotencyKey = 'insp-${submission.assetId.substring(0, submission.assetId.length.clamp(0, 8))}-${DateTime.now().millisecondsSinceEpoch}';

    final headers = _buildHeaders();
    headers['Idempotency-Key'] = idempotencyKey;
    headers['If-Match'] = '"${submission.version}"';

    http.Response response;

    try {
      response = await _client
          .post(
            uri,
            headers: headers,
            body: jsonEncode(submission.toApiJson()),
          )
          .timeout(const Duration(seconds: 8));
    } on TimeoutException {
      throw const ApiException(504, 'Gateway Timeout', 'Request timed out after 8 seconds.', 'timeout');
    } on SocketException catch (e) {
      throw ApiException(503, 'Network Unavailable', 'Cannot submit inspection: ${e.message}', 'network_error');
    } on http.ClientException catch (e) {
      throw ApiException(503, 'Connection Failed', e.message, 'client_error');
    }

    if (response.statusCode != 200 && response.statusCode != 201) {
      throw ApiException(
        response.statusCode,
        'Inspection Submission Failed',
        response.body,
        'submission_failed',
      );
    }
  }

  /// Fetches assigned field tasks for technician via GET /api/v1/technician/field-tasks.
  /// Fails closed: Never returns fabricated task lists on failure.
  Future<List<FieldTaskModel>> getFieldTasks() async {
    final uri = Uri.parse('$baseUrl/api/v1/technician/field-tasks');
    http.Response response;

    try {
      response = await _client.get(uri, headers: _buildHeaders()).timeout(const Duration(seconds: 8));
    } on TimeoutException {
      throw const ApiException(504, 'Gateway Timeout', 'Request timed out after 8 seconds.', 'timeout');
    } on SocketException catch (e) {
      throw ApiException(503, 'Network Unavailable', 'Cannot reach task server: ${e.message}', 'network_error');
    } on http.ClientException catch (e) {
      throw ApiException(503, 'Connection Failed', e.message, 'client_error');
    }

    if (response.statusCode == 200) {
      try {
        final list = jsonDecode(response.body) as List<dynamic>;
        return list.map((e) => FieldTaskModel.fromJson(e as Map<String, dynamic>)).toList();
      } catch (e) {
        throw ApiException(500, 'Malformed Response', 'Server returned invalid JSON list: $e', 'malformed_json');
      }
    } else if (response.statusCode == 401) {
      throw const ApiException(401, 'Session Expired', 'Please re-authenticate your technician session.', 'unauthenticated');
    } else if (response.statusCode == 403) {
      throw const ApiException(403, 'Access Forbidden', 'Technician privileges required.', 'forbidden');
    } else {
      throw ApiException(response.statusCode, 'Task Service Error', response.body, 'task_error');
    }
  }
}
