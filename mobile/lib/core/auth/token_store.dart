import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Tokens da sessão do aplicativo.
class AppTokens {
  const AppTokens({required this.accessToken, required this.accessTokenExpiresAt, required this.refreshToken});

  final String accessToken;
  final DateTime accessTokenExpiresAt;
  final String refreshToken;

  /// Considera vencido 30 segundos antes, para não mandar um token que vence no caminho.
  bool get accessTokenExpired => DateTime.now().toUtc().isAfter(accessTokenExpiresAt.subtract(const Duration(seconds: 30)));
}

/// Guarda os tokens no armazenamento seguro do aparelho (Keychain no iPhone, Keystore no Android).
/// Nada de token em SharedPreferences ou arquivo comum.
abstract interface class TokenStore {
  Future<AppTokens?> read();
  Future<void> write(AppTokens tokens);
  Future<void> clear();
}

class SecureTokenStore implements TokenStore {
  SecureTokenStore([FlutterSecureStorage? storage]) : _storage = storage ?? const FlutterSecureStorage();

  final FlutterSecureStorage _storage;

  static const _access = 'access_token';
  static const _expires = 'access_token_expires_at';
  static const _refresh = 'refresh_token';

  @override
  Future<AppTokens?> read() async {
    final values = await _storage.readAll();
    final access = values[_access];
    final refresh = values[_refresh];
    final expires = DateTime.tryParse(values[_expires] ?? '');
    if (access == null || refresh == null || expires == null) return null;
    return AppTokens(accessToken: access, accessTokenExpiresAt: expires, refreshToken: refresh);
  }

  @override
  Future<void> write(AppTokens tokens) async {
    await _storage.write(key: _access, value: tokens.accessToken);
    await _storage.write(key: _expires, value: tokens.accessTokenExpiresAt.toUtc().toIso8601String());
    await _storage.write(key: _refresh, value: tokens.refreshToken);
  }

  @override
  Future<void> clear() async {
    await _storage.delete(key: _access);
    await _storage.delete(key: _expires);
    await _storage.delete(key: _refresh);
  }
}

/// Usado nos testes.
class MemoryTokenStore implements TokenStore {
  AppTokens? tokens;

  @override
  Future<void> clear() async => tokens = null;

  @override
  Future<AppTokens?> read() async => tokens;

  @override
  Future<void> write(AppTokens tokens) async => this.tokens = tokens;
}
