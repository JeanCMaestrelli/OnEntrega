import 'models.dart';

class SavedLogin {
  const SavedLogin({
    required this.userId,
    required this.phone,
    required this.accessToken,
    required this.refreshToken,
    required this.expiresAt,
  });
  final String userId;
  final String phone;
  final String accessToken;
  final String refreshToken;
  final DateTime expiresAt;

  Json toJson() => {
    'version': 1,
    'userId': userId,
    'phone': phone,
    'accessToken': accessToken,
    'refreshToken': refreshToken,
    'expiresAt': expiresAt.toUtc().toIso8601String(),
  };
  factory SavedLogin.fromJson(Json json) {
    if (json['version'] != 1 ||
        [
          json['userId'],
          json['phone'],
          json['accessToken'],
          json['refreshToken'],
        ].any((v) => v is! String || v.isEmpty) ||
        json['expiresAt'] is! String) {
      throw const FormatException('Invalid saved session.');
    }
    return SavedLogin(
      userId: json['userId'] as String,
      phone: json['phone'] as String,
      accessToken: json['accessToken'] as String,
      refreshToken: json['refreshToken'] as String,
      expiresAt: DateTime.parse(json['expiresAt'] as String).toUtc(),
    );
  }
}

abstract interface class SessionStore {
  Future<SavedLogin?> read();
  Future<void> write(SavedLogin login);
  Future<void> delete();
}

class NoSessionStore implements SessionStore {
  const NoSessionStore();
  @override
  Future<SavedLogin?> read() async => null;
  @override
  Future<void> write(SavedLogin login) async {}
  @override
  Future<void> delete() async {}
}
