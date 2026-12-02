import 'dart:convert';

import 'package:shared_preferences/shared_preferences.dart';

/// Cache local das últimas respostas da API (biblioteca, documentos, análises, flashcards...),
/// para o app abrir rápido e mostrar o que já tinha quando estiver sem internet.
/// Guarda só JSON de leitura; nunca tokens. Os PDFs ficam em arquivos (ver DocumentFiles).
class JsonCache {
  JsonCache(this._prefs);

  final SharedPreferences _prefs;
  static const _prefix = 'cache:';

  Future<void> put(String key, Object? json) async {
    await _prefs.setString('$_prefix$key', jsonEncode({'at': DateTime.now().toUtc().toIso8601String(), 'data': json}));
  }

  CachedValue? get(String key) {
    final raw = _prefs.getString('$_prefix$key');
    if (raw == null) return null;
    try {
      final map = jsonDecode(raw) as Map<String, Object?>;
      return CachedValue(DateTime.parse(map['at']! as String), map['data']);
    } catch (_) {
      return null;
    }
  }

  Future<void> remove(String key) => _prefs.remove('$_prefix$key');

  /// Ao sair da conta, nada do usuário anterior fica no aparelho.
  Future<void> clear() async {
    for (final key in _prefs.getKeys().where((k) => k.startsWith(_prefix)).toList()) {
      await _prefs.remove(key);
    }
  }
}

class CachedValue {
  const CachedValue(this.savedAt, this.data);

  final DateTime savedAt;
  final Object? data;
}
