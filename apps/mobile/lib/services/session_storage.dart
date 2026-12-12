import 'dart:io';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Persisted native session storage abstraction so unit tests remain fast
/// and deterministic while production builds use Android KeyStore backing.
abstract class SessionStorage {
  Future<({String? token, String? username})> readSession();
  Future<void> writeSession({required String token, String? username});
  Future<void> clearSession();
}

/// Durable non-secret logout tombstone store keyed by SHA-256 token hash (or
/// `*` wildcard) so a failed secure-storage deletion can never silently restore
/// a logged-out session across process restarts.
abstract class LogoutTombstoneStore {
  Future<String?> readTombstoneHash();
  Future<void> writeTombstoneHash(String tokenHash);
  Future<void> clearTombstone();
}

/// App-private file-backed tombstone store containing only a SHA-256 hex digest
/// (never raw bearer tokens or PII).
class FileLogoutTombstoneStore implements LogoutTombstoneStore {
  final File _file;

  const FileLogoutTombstoneStore(this._file);

  factory FileLogoutTombstoneStore.defaultLocation() {
    final path =
        '${Directory.systemTemp.path}${Platform.pathSeparator}goldtech_field_logout_tombstone.hash';
    return FileLogoutTombstoneStore(File(path));
  }

  @override
  Future<String?> readTombstoneHash() async {
    if (!await _file.exists()) return null;
    final raw = (await _file.readAsString()).trim();
    return raw.isEmpty ? null : raw;
  }

  @override
  Future<void> writeTombstoneHash(String tokenHash) async {
    await _file.writeAsString(tokenHash.trim(), flush: true);
  }

  @override
  Future<void> clearTombstone() async {
    if (await _file.exists()) {
      await _file.delete();
    }
  }
}

/// Production `flutter_secure_storage` adapter using Android KeyStore AES-GCM.
class SecureSessionStorage implements SessionStorage, LogoutTombstoneStore {
  static const _tokenKey = 'goldtech_field_access_token';
  static const _usernameKey = 'goldtech_field_username';
  static const _tombstoneKey = 'goldtech_field_logout_tombstone';

  final FlutterSecureStorage _storage;
  final LogoutTombstoneStore? _fallbackTombstoneStore;

  const SecureSessionStorage({
    FlutterSecureStorage storage = const FlutterSecureStorage(
      aOptions: AndroidOptions(),
    ),
    LogoutTombstoneStore? fallbackTombstoneStore,
  })  : _storage = storage,
        _fallbackTombstoneStore = fallbackTombstoneStore;

  @override
  Future<({String? token, String? username})> readSession() async {
    final token = await _storage.read(key: _tokenKey);
    final username = await _storage.read(key: _usernameKey);
    return (token: token, username: username);
  }

  @override
  Future<void> writeSession({required String token, String? username}) async {
    await _storage.write(key: _tokenKey, value: token);
    if (username != null && username.isNotEmpty) {
      await _storage.write(key: _usernameKey, value: username);
    } else {
      await _storage.delete(key: _usernameKey);
    }
  }

  @override
  Future<void> clearSession() async {
    Object? deleteFailure;
    try {
      await _storage.delete(key: _tokenKey);
    } catch (e) {
      deleteFailure = e;
      try {
        await _storage.write(key: _tokenKey, value: '');
      } catch (_) {
        // Fallback overwrite failed; caller will persist fail-closed tombstone.
      }
    }
    try {
      await _storage.delete(key: _usernameKey);
    } catch (e) {
      deleteFailure ??= e;
    }
    if (deleteFailure != null) {
      throw deleteFailure;
    }
  }

  @override
  Future<String?> readTombstoneHash() async {
    String? fallbackHash;
    Object? fallbackError;
    if (_fallbackTombstoneStore != null) {
      try {
        fallbackHash = await _fallbackTombstoneStore.readTombstoneHash();
      } catch (e) {
        fallbackError = e;
      }
    }
    if (fallbackHash != null && fallbackHash.isNotEmpty) {
      return fallbackHash;
    }

    try {
      final stored = await _storage.read(key: _tombstoneKey);
      if (stored != null && stored.trim().isNotEmpty) {
        return stored.trim();
      }
    } catch (e) {
      if (fallbackError != null) rethrow;
      rethrow;
    }

    if (fallbackError != null) {
      throw fallbackError;
    }
    return null;
  }

  @override
  Future<void> writeTombstoneHash(String tokenHash) async {
    var written = false;
    Object? lastError;

    if (_fallbackTombstoneStore != null) {
      try {
        await _fallbackTombstoneStore.writeTombstoneHash(tokenHash);
        written = true;
      } catch (e) {
        lastError = e;
      }
    }

    try {
      await _storage.write(key: _tombstoneKey, value: tokenHash);
      written = true;
    } catch (e) {
      lastError = e;
    }

    if (!written && lastError != null) {
      throw lastError;
    }
  }

  @override
  Future<void> clearTombstone() async {
    try {
      await _fallbackTombstoneStore?.clearTombstone();
    } catch (_) {
      // Best-effort cleanup of fallback tombstone.
    }
    try {
      await _storage.delete(key: _tombstoneKey);
    } catch (_) {
      // Best-effort cleanup of keystore tombstone.
    }
  }
}
