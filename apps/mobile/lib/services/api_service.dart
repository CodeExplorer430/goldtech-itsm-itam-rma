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

part 'api_service_auth.dart';
part 'api_service_field.dart';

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
  int get sessionEpoch => _sessionEpoch;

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
    String? fallbackDetail,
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
    String? detail = fallbackDetail;
    String code = fallbackCode;

    switch (response.statusCode) {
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
}
