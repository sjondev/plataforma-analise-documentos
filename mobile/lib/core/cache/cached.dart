import '../errors/api_error.dart';
import 'json_cache.dart';

/// Resultado que pode ter vindo do cache do aparelho (sem conexão).
class Cached<T> {
  const Cached(this.value, {this.savedAt});

  final T value;

  /// Preenchido quando o valor veio do cache porque a API não respondeu.
  final DateTime? savedAt;

  bool get fromCache => savedAt != null;
}

/// Busca na API e guarda no cache. Sem conexão, devolve a última versão guardada (se houver).
/// Erros da API (404, 401...) continuam sendo erros: o cache só cobre a falta de conexão.
Future<Cached<T>> fetchCached<T>({
  required JsonCache cache,
  required String key,
  required Future<T> Function() fetch,
  required Object? Function(T value) toJson,
  required T Function(Object? json) fromJson,
}) async {
  try {
    final value = await fetch();
    await cache.put(key, toJson(value));
    return Cached(value);
  } catch (e) {
    final error = ApiError.from(e);
    final saved = error.isOffline ? cache.get(key) : null;
    if (saved == null) throw error;
    return Cached(fromJson(saved.data), savedAt: saved.savedAt);
  }
}
