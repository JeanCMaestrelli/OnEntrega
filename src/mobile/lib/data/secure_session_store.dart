import 'dart:convert';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'models.dart';
import 'session_store.dart';

class SecureSessionStore implements SessionStore {
  SecureSessionStore(String apiOrigin, {FlutterSecureStorage? storage})
    : _storage = storage ?? const FlutterSecureStorage(),
      _key = 'onentrega.session.v1.${Uri.encodeComponent(apiOrigin)}';
  final FlutterSecureStorage _storage;
  final String _key;

  @override
  Future<SavedLogin?> read() async {
    final value = await _storage.read(key: _key);
    if (value == null) return null;
    final decoded = jsonDecode(value);
    if (decoded is! Json) {
      throw const FormatException('Invalid saved session.');
    }
    return SavedLogin.fromJson(decoded);
  }

  @override
  Future<void> write(SavedLogin login) =>
      _storage.write(key: _key, value: jsonEncode(login.toJson()));
  @override
  Future<void> delete() => _storage.delete(key: _key);
}
