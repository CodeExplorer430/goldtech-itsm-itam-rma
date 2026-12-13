import 'dart:io';
import 'package:flutter/services.dart';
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

/// App-private persistent file-backed tombstone store containing only a SHA-256
/// hex digest (never raw bearer tokens or PII, and never `/tmp` or cacheDir).
class FileLogoutTombstoneStore implements LogoutTombstoneStore {
  static const MethodChannel _storageChannel = MethodChannel('com.goldtech.field/storage');
  static const String _fileName = 'goldtech_field_logout_tombstone.hash';

  final Future<File?> Function() _resolveFile;

  FileLogoutTombstoneStore(File file) : _resolveFile = (() async => file);

  FileLogoutTombstoneStore.appPrivate() : _resolveFile = _resolveAppPrivateFile;

  static Future<File?> _resolveAppPrivateFile() async {
    if (Platform.isAndroid) {
      try {
        final dirPath = await _storageChannel.invokeMethod<String>('getNoBackupFilesDir');
        if (dirPath != null && dirPath.trim().isNotEmpty) {
          return File('${dirPath.trim()}${Platform.pathSeparator}$_fileName');
        }
      } on MissingPluginException {
        // Non-Android test host without platform channel; fall back to keystore tombstone.
      } on PlatformException {
        // Fall back to keystore tombstone rather than writing to evictable/world-writable temp.
      }
      return null;
    }

    if (Platform.isLinux || Platform.isMacOS) {
      final xdgState = Platform.environment['XDG_STATE_HOME']?.trim();
      final home = Platform.environment['HOME']?.trim();
      final base = (xdgState != null && xdgState.isNotEmpty)
          ? xdgState
          : (home != null && home.isNotEmpty ? '$home/.local/state' : null);
      if (base == null) return null;
      return File('$base/goldtech_field/$_fileName');
    }

    if (Platform.isWindows) {
      final localAppData = Platform.environment['LOCALAPPDATA']?.trim();
      if (localAppData == null || localAppData.isEmpty) return null;
      return File('$localAppData\\goldtech_field\\$_fileName');
    }

    return null;
  }

  static Future<void> _restrictPosixPermissions(Directory dir, File file) async {
    if (!(Platform.isLinux || Platform.isMacOS)) return;
    try {
      await Process.run('chmod', ['700', dir.path]);
      await Process.run('chmod', ['600', file.path]);
    } catch (_) {
      // Best-effort POSIX permission hardening on desktop environments.
    }
  }

  @override
  Future<String?> readTombstoneHash() async {
    final file = await _resolveFile();
    if (file == null || !await file.exists()) return null;
    final raw = (await file.readAsString()).trim();
    return raw.isEmpty ? null : raw;
  }

  @override
  Future<void> writeTombstoneHash(String tokenHash) async {
    final file = await _resolveFile();
    if (file == null) {
      throw const FileSystemException('No app-private persistent directory available');
    }
    final dir = file.parent;
    if (!await dir.exists()) {
      await dir.create(recursive: true);
    }
    await file.writeAsString(tokenHash.trim(), flush: true);
    await _restrictPosixPermissions(dir, file);
  }

  @override
  Future<void> clearTombstone() async {
    final file = await _resolveFile();
    if (file != null && await file.exists()) {
      await file.delete();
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

    final stored = await _storage.read(key: _tombstoneKey);
    if (stored != null && stored.trim().isNotEmpty) {
      return stored.trim();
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
