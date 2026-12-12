part of 'api_service.dart';

extension MobileApiServiceAuth on MobileApiService {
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
      if (epoch != _sessionEpoch) return const SessionRestoreResult(SessionRestoreStatus.superseded);
      await _clearSessionState(expectedEpoch: epoch);
      return const SessionRestoreResult(
        SessionRestoreStatus.invalidResponse,
        'Saved session could not be read. Please sign in again.',
      );
    }

    if (epoch != _sessionEpoch) return const SessionRestoreResult(SessionRestoreStatus.superseded);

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
      // Shared field devices must fail closed: clear local credentials whenever a saved
      // token cannot be verified (including transient outages) so the next operator must
      // re-authenticate against /api/v1/auth/me rather than retrying stale custody tokens.
      await _clearSessionState(expectedEpoch: epoch);
      if (e.statusCode == 401) {
        return const SessionRestoreResult(SessionRestoreStatus.revoked, 'Previous session expired or was revoked. Please sign in again.');
      }
      if (e.statusCode == 403 || e.code == 'forbidden_role') {
        return const SessionRestoreResult(SessionRestoreStatus.unauthorizedRole, 'Access denied: Technician or Supervisor role is required to use Goldtech Field.');
      }
      if (e.code == 'malformed_json') {
        return const SessionRestoreResult(SessionRestoreStatus.invalidResponse, 'Saved session could not be verified due to an invalid server response. Please sign in again.');
      }
      return const SessionRestoreResult(SessionRestoreStatus.serverUnavailable, 'Could not verify your saved session because the server is unavailable. Please sign in again.');
    } catch (_) {
      if (epoch != _sessionEpoch) return const SessionRestoreResult(SessionRestoreStatus.superseded);
      // Clear unverified cached credentials on unexpected/transient restore failures.
      await _clearSessionState(expectedEpoch: epoch);
      return const SessionRestoreResult(SessionRestoreStatus.serverUnavailable, 'Could not verify your saved session. Please sign in again.');
    }
  }

  /// Restores a previously persisted session token from secure storage and
  /// validates it via `/api/v1/auth/me`. Returns true only when verified.
  Future<bool> restoreSession() async {
    final result = await restoreVerifiedSession();
    return result.isAuthenticated;
  }

  Future<void> _clearSessionState({int? expectedEpoch}) async {
    if (expectedEpoch != null && expectedEpoch != _sessionEpoch) return;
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

  ({String id, List<String> roles}) _parseAndValidateMe(http.Response response) {
    final data = _decodeJsonObject(response, 'auth/me');
    final id = data['id'];
    if (id is! String || id.trim().isEmpty) {
      throw const ApiException(500, 'Malformed Response', 'Identity payload is missing a valid id.', 'malformed_json');
    }
    final rawRoles = data['roles'];
    if (rawRoles is! List<dynamic>) {
      throw const ApiException(500, 'Malformed Response', 'Identity payload is missing a valid roles array.', 'malformed_json');
    }
    final roles = <String>[];
    for (final entry in rawRoles) {
      if (entry is! String || entry.trim().isEmpty) {
        throw const ApiException(500, 'Malformed Response', 'Identity payload contains an invalid role entry.', 'malformed_json');
      }
      roles.add(entry.trim());
    }
    return (id: id.trim(), roles: roles);
  }

  Future<void> _bestEffortRevokeToken(String token) async {
    try {
      final uri = Uri.parse('$baseUrl/api/v1/auth/logout');
      await _send(
        () => _client.post(uri, headers: _buildHeaders(tokenOverride: token)),
        timeout: const Duration(seconds: 10),
        networkErrorMessage: 'Cannot reach authentication server to revoke session',
      );
    } catch (_) {
      // Best-effort revocation must never block local session cleanup.
    }
  }

  Future<List<String>> _verifyFieldTokenWithMe(String token, int epoch, {bool revokeOnSuperseded = false}) async {
    const superseded = ApiException(409, 'Session Superseded', 'Session action was superseded by a newer session state.', 'session_superseded');
    final uri = Uri.parse('$baseUrl/api/v1/auth/me');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders(tokenOverride: token)),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot verify session',
    );

    if (epoch != _sessionEpoch) {
      if (revokeOnSuperseded) await _bestEffortRevokeToken(token);
      throw superseded;
    }
    if (response.statusCode != 200) {
      throw await _buildProblemException(response, fallbackTitle: 'Identity Verification Error', fallbackCode: 'me_error', revokeSessionOn401: false);
    }

    final parsed = _parseAndValidateMe(response);
    if (!MobileApiService.isFieldRoleAuthorized(parsed.roles)) {
      await _bestEffortRevokeToken(token);
      if (epoch != _sessionEpoch) throw superseded;
      throw const ApiException(403, 'Access Denied', 'Access denied: Technician or Supervisor role is required to use Goldtech Field.', 'forbidden_role');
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
        body: jsonEncode({'username': trimmedUsername, 'password': password, 'useCookies': false}),
      ),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot connect to authentication service',
    );

    if (epoch != _sessionEpoch) {
      throw const ApiException(409, 'Session Superseded', 'Login was superseded by a newer session action.', 'session_superseded');
    }

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'login');
      final token = data['accessToken'];
      if (token is! String || token.trim().isEmpty) {
        throw const ApiException(500, 'Malformed Response', 'Login response is missing a valid accessToken.', 'malformed_json');
      }
      final cleanToken = token.trim();

      late final List<String> roles;
      try {
        roles = await _verifyFieldTokenWithMe(cleanToken, epoch, revokeOnSuperseded: true);
      } catch (_) {
        if (epoch == _sessionEpoch) await _clearSessionState(expectedEpoch: epoch);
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
        fallbackDetail: 'Invalid username or password, or account temporarily locked. Use your full @goldtech.example email.',
        fallbackCode: 'invalid_credentials',
        revokeSessionOn401: false,
      );
    }
    throw await _buildProblemException(response, fallbackTitle: 'Authentication Error', fallbackCode: 'auth_error', revokeSessionOn401: false);
  }

  /// Verifies current identity and technician role via GET /api/v1/auth/me.
  Future<Map<String, dynamic>> getMe() async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/auth/me');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot verify session',
    );

    if (response.statusCode == 200) {
      final parsed = _parseAndValidateMe(response);
      if (requestEpoch == _sessionEpoch) _currentRoles = List.unmodifiable(parsed.roles);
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
      timeout: const Duration(seconds: 15),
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
}
