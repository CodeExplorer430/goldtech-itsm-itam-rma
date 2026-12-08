import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Persisted native session storage abstraction so unit tests remain fast
/// and deterministic while production builds use Android KeyStore backing.
abstract class SessionStorage {
  Future<({String? token, String? username})> readSession();
  Future<void> writeSession({required String token, String? username});
  Future<void> clearSession();
}

/// Production `flutter_secure_storage` adapter using Android KeyStore AES-GCM.
class SecureSessionStorage implements SessionStorage {
  static const _tokenKey = 'goldtech_field_access_token';
  static const _usernameKey = 'goldtech_field_username';

  final FlutterSecureStorage _storage;

  const SecureSessionStorage({
    FlutterSecureStorage storage = const FlutterSecureStorage(
      aOptions: AndroidOptions(),
    ),
  }) : _storage = storage;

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
    await _storage.delete(key: _tokenKey);
    await _storage.delete(key: _usernameKey);
  }
}
