part of 'api_service.dart';

extension MobileApiServiceAuth on MobileApiService {
  static const Duration _logoutTimeout = Duration(seconds: 8);
  static const String _unconfirmedLogoutNotice =
      'Signed out on this device, but server revocation could not be confirmed. Your local session has been cleared.';

  Future<T> _withStorageLock<T>(Future<T> Function() fn) {
    final prev = _storageQueue;
    final completer = Completer<void>();
    _storageQueue = completer.future;
    return prev.then((_) => fn()).whenComplete(completer.complete);
  }

  List<LogoutTombstoneStore> _allTombstoneStores() {
    final stores = <LogoutTombstoneStore>[];
    final explicit = _tombstoneStore;
    if (explicit != null) {
      stores.add(explicit);
    }
    final storage = _sessionStorage;
    if (storage is LogoutTombstoneStore && !identical(storage, explicit)) {
      stores.add(storage as LogoutTombstoneStore);
    }
    return stores;
  }

  Future<String?> _readLogoutTombstone() async {
    for (final store in _allTombstoneStores()) {
      final hash = await store.readTombstoneHash();
      if (hash != null && hash.trim().isNotEmpty) {
        return hash.trim();
      }
    }
    return null;
  }

  Future<void> _writeLogoutTombstone(String tokenHash) async {
    for (final store in _allTombstoneStores()) {
      try {
        await store.writeTombstoneHash(tokenHash);
      } catch (_) {
        // Continue trying remaining durable tombstone targets.
      }
    }
  }

  Future<void> _clearLogoutTombstones() async {
    for (final store in _allTombstoneStores()) {
      try {
        await store.clearTombstone();
      } catch (_) {
        // Best-effort cleanup once secure storage is confirmed cleared/replaced.
      }
    }
  }

  /// Restores a previously persisted session token from secure storage and
  /// verifies it against `GET /api/v1/auth/me` before opening a session.
  /// Fails closed on any error, logout tombstone, missing/disallowed role, or concurrent change.
  Future<SessionRestoreResult> restoreVerifiedSession() async {
    final epoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentUserId = null;
    _currentRoles = const [];

    if (_sessionStorage == null) {
      return const SessionRestoreResult(SessionRestoreStatus.noSession);
    }

    late final ({String? token, String? username}) stored;
    String? tombstoneHash;
    try {
      final snapshot = await _withStorageLock(() async {
        final session = await _sessionStorage.readSession();
        final tombstone = await _readLogoutTombstone();
        return (session: session, tombstone: tombstone);
      });
      stored = snapshot.session;
      tombstoneHash = snapshot.tombstone;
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
      if (tombstoneHash != null) {
        await _withStorageLock(() async {
          if (epoch == _sessionEpoch) {
            await _clearLogoutTombstones();
          }
        });
      }
      return const SessionRestoreResult(SessionRestoreStatus.noSession);
    }

    if (tombstoneHash != null &&
        (tombstoneHash == '*' || tombstoneHash == sha256Hex(token))) {
      // Fail closed: previous logout could not delete secure storage; never auto-restore.
      await _clearStoredSessionWithTombstone(expectedEpoch: epoch, loggedOutToken: token);
      return const SessionRestoreResult(
        SessionRestoreStatus.revoked,
        'Previous session was signed out. Please sign in again.',
      );
    }

    try {
      final verified = await _verifyFieldTokenWithMe(token, epoch);
      _authToken = token;
      _currentUsername = stored.username;
      _currentUserId = verified.id;
      _currentRoles = List.unmodifiable(verified.roles);
      return const SessionRestoreResult(SessionRestoreStatus.authenticated);
    } on ApiException catch (e) {
      if (epoch != _sessionEpoch || e.code == 'session_superseded') {
        return const SessionRestoreResult(SessionRestoreStatus.superseded);
      }
      // Shared field devices must fail closed: clear local credentials whenever a saved
      // token cannot be verified (including transient outages) so the next operator must
      // re-authenticate against /api/v1/auth/me rather than retrying stale custody tokens.
      await _clearSessionState(expectedEpoch: epoch, loggedOutToken: token);
      if (e.statusCode == 401) {
        return const SessionRestoreResult(
          SessionRestoreStatus.revoked,
          'Previous session expired or was revoked. Please sign in again.',
        );
      }
      if (e.statusCode == 403 || e.code == 'forbidden_role') {
        return const SessionRestoreResult(
          SessionRestoreStatus.unauthorizedRole,
          'Access denied: Technician or Supervisor role is required to use Goldtech Field.',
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
      if (epoch != _sessionEpoch) return const SessionRestoreResult(SessionRestoreStatus.superseded);
      await _clearSessionState(expectedEpoch: epoch, loggedOutToken: token);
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

  Future<bool> _clearStoredSessionWithTombstone({
    required int expectedEpoch,
    String? loggedOutToken,
  }) async {
    final storage = _sessionStorage;
    if (storage == null) return true;
    return _withStorageLock(() async {
      if (expectedEpoch != _sessionEpoch) return true;
      try {
        await storage.clearSession();
        await _clearLogoutTombstones();
        return true;
      } catch (_) {
        // Secure storage deletion failed: write a durable hash tombstone so a
        // process restart cannot silently restore the logged-out token.
        final hash = (loggedOutToken != null && loggedOutToken.isNotEmpty)
            ? sha256Hex(loggedOutToken)
            : '*';
        await _writeLogoutTombstone(hash);
        return false;
      }
    });
  }

  Future<int?> _clearSessionState({int? expectedEpoch, String? loggedOutToken}) async {
    if (expectedEpoch != null && expectedEpoch != _sessionEpoch) return null;
    final previousToken = loggedOutToken ?? _authToken;
    final clearEpoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentUserId = null;
    _currentRoles = const [];
    await _clearStoredSessionWithTombstone(
      expectedEpoch: clearEpoch,
      loggedOutToken: previousToken,
    );
    return clearEpoch;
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

  String? _tryExtractAccessToken(http.Response response) {
    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map<String, dynamic>) {
        final raw = decoded['accessToken'];
        if (raw is String && raw.trim().isNotEmpty) {
          return raw.trim();
        }
      }
    } catch (_) {
      // Ignore malformed superseded payload.
    }
    return null;
  }

  Future<void> _bestEffortRevokeToken(String token) async {
    try {
      final uri = Uri.parse('$baseUrl/api/v1/auth/logout');
      await _send(
        () => _client.post(uri, headers: _buildHeaders(tokenOverride: token)),
        timeout: _logoutTimeout,
        networkErrorMessage: 'Cannot reach authentication server to revoke session',
      );
    } catch (_) {
      // Best-effort revocation must never block local session cleanup.
    }
  }

  Future<({String id, List<String> roles})> _verifyFieldTokenWithMe(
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
      timeout: const Duration(seconds: 30),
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
    if (!MobileApiService.isFieldRoleAuthorized(parsed.roles)) {
      await _bestEffortRevokeToken(token);
      if (epoch != _sessionEpoch) throw superseded;
      throw const ApiException(
        403,
        'Access Denied',
        'Access denied: Technician or Supervisor role is required to use Goldtech Field.',
        'forbidden_role',
      );
    }

    if (epoch != _sessionEpoch) {
      if (revokeOnSuperseded) await _bestEffortRevokeToken(token);
      throw superseded;
    }
    return parsed;
  }

  /// Authenticates native technician session via POST /api/v1/auth/login,
  /// verifies Technician/Supervisor role via GET /api/v1/auth/me, and only
  /// then persists the token to secure storage.
  Future<Map<String, dynamic>> login(String username, String password) async {
    final epoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentUserId = null;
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
      if (response.statusCode == 200) {
        final orphanToken = _tryExtractAccessToken(response);
        if (orphanToken != null) {
          await _bestEffortRevokeToken(orphanToken);
        }
      }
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

      late final ({String id, List<String> roles}) verified;
      try {
        verified = await _verifyFieldTokenWithMe(cleanToken, epoch, revokeOnSuperseded: true);
      } catch (_) {
        if (epoch == _sessionEpoch) {
          await _clearSessionState(expectedEpoch: epoch, loggedOutToken: cleanToken);
        }
        rethrow;
      }

      if (epoch != _sessionEpoch) {
        await _bestEffortRevokeToken(cleanToken);
        throw const ApiException(
          409,
          'Session Superseded',
          'Login was superseded by a newer session action.',
          'session_superseded',
        );
      }

      _authToken = cleanToken;
      _currentUsername = trimmedUsername;
      _currentUserId = verified.id;
      _currentRoles = List.unmodifiable(verified.roles);

      final storage = _sessionStorage;
      if (storage != null) {
        await _withStorageLock(() async {
          if (epoch != _sessionEpoch) return;
          try {
            await storage.writeSession(token: cleanToken, username: trimmedUsername);
            await _clearLogoutTombstones();
          } catch (_) {
            // Keep verified in-memory session active if secure storage write fails,
            // and keep any prior logout tombstone intact so old tokens cannot resurrect.
          }
        });
      }
      return data;
    }

    if (response.statusCode == 401) {
      throw await _buildProblemException(
        response,
        fallbackTitle: 'Invalid Credentials',
        fallbackDetail:
            'Invalid username or password, or account temporarily locked. Use your full @goldtech.example email.',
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
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot verify session',
    );

    if (response.statusCode == 200) {
      final parsed = _parseAndValidateMe(response);
      if (requestEpoch == _sessionEpoch) {
        _currentUserId = parsed.id;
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

  /// Fail-closed sign-out: synchronously advances session epoch and clears
  /// in-memory credentials, immediately clears secure storage (or writes a
  /// durable hash tombstone if deletion fails) BEFORE network revocation so a
  /// process kill mid-request can never restore the logged-out session, while
  /// guarding storage cleanup against any concurrent newer login epoch.
  Future<LogoutResult> logout() async {
    final token = _authToken;
    final epoch = ++_sessionEpoch;
    _authToken = null;
    _currentUsername = null;
    _currentUserId = null;
    _currentRoles = const [];

    final localStorageCleared = await _clearStoredSessionWithTombstone(
      expectedEpoch: epoch,
      loggedOutToken: token,
    );

    var remoteRevoked = token == null || token.isEmpty;
    if (!remoteRevoked) {
      try {
        final uri = Uri.parse('$baseUrl/api/v1/auth/logout');
        final response = await _send(
          () => _client.post(uri, headers: _buildHeaders(tokenOverride: token)),
          timeout: _logoutTimeout,
          networkErrorMessage: 'Cannot reach authentication server to revoke session',
        );
        remoteRevoked =
            response.statusCode == 204 || response.statusCode == 200 || response.statusCode == 401;
      } catch (_) {
        remoteRevoked = false;
      }
    }

    final superseded = epoch != _sessionEpoch;
    return LogoutResult(
      remoteRevoked: remoteRevoked,
      localStorageCleared: localStorageCleared,
      superseded: superseded,
      noticeMessage: (!superseded && !remoteRevoked) ? _unconfirmedLogoutNotice : null,
    );
  }
}
