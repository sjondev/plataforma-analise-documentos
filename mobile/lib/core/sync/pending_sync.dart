import 'dart:async';
import 'dart:convert';

import 'package:connectivity_plus/connectivity_plus.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:shared_preferences/shared_preferences.dart';

import '../api/generated/api_client.dart';
import '../errors/api_error.dart';
import '../providers.dart';

/// O que foi feito sem internet e ainda precisa chegar ao servidor:
/// - progresso de leitura (só o último de cada documento vale);
/// - revisões de flashcards, na ordem em que foram feitas.
///
/// Envia quando a conexão volta, quando o app abre e depois de cada ação. Se o servidor recusar
/// um item (ex.: flashcard apagado em outro aparelho), o item é descartado para não travar a fila.
class PendingSync {
  PendingSync(this._prefs, this._api);

  final SharedPreferences _prefs;
  final ApiClient _api;
  static const _progressKey = 'sync:progress';
  static const _reviewsKey = 'sync:reviews';
  Future<void>? _flushing;

  Map<String, Object?> _progress() => (jsonDecode(_prefs.getString(_progressKey) ?? '{}') as Map).cast<String, Object?>();
  List<Object?> _reviews() => jsonDecode(_prefs.getString(_reviewsKey) ?? '[]') as List<Object?>;

  int get pendingCount => _progress().length + _reviews().length;

  /// Salva a página (e a frase do Ouvir) e tenta enviar. Sem internet, fica guardado.
  Future<void> saveProgress(String documentId, int page, int? sentence) async {
    final all = _progress()..[documentId] = {'page': page, 'sentence': sentence};
    await _prefs.setString(_progressKey, jsonEncode(all));
    unawaited(flush());
  }

  /// Progresso ainda não enviado deste documento (para o leitor abrir onde a pessoa parou, mesmo offline).
  ({int page, int? sentence})? localProgress(String documentId) {
    final value = _progress()[documentId];
    if (value is! Map) return null;
    return (page: value['page'] as int, sentence: value['sentence'] as int?);
  }

  Future<void> queueReview(String cardId, ReviewGrade grade) async {
    final all = _reviews()..add({'card': cardId, 'grade': grade.toJson()});
    await _prefs.setString(_reviewsKey, jsonEncode(all));
  }

  Future<void> flush() => _flushing ??= _flush().whenComplete(() => _flushing = null);

  Future<void> _flush() async {
    for (final entry in _progress().entries) {
      final value = entry.value as Map;
      try {
        await _api.reading.putApiV1DocumentsByDocumentIdProgress(
          documentId: entry.key,
          body: ProgressRequest(currentPage: value['page'] as int, listeningSentence: value['sentence'] as int?),
        );
      } catch (e) {
        if (ApiError.from(e).isOffline) return;
      }

      // Só remove se ninguém salvou um progresso mais novo enquanto enviava.
      final now = _progress();
      if (jsonEncode(now[entry.key]) == jsonEncode(value)) {
        now.remove(entry.key);
        await _prefs.setString(_progressKey, jsonEncode(now));
      }
    }

    while (_reviews().isNotEmpty) {
      final item = _reviews().first as Map;
      try {
        await _api.study.postApiV1FlashcardsByIdReview(
          id: item['card'] as String,
          body: ReviewRequest(grade: ReviewGrade.fromJson(item['grade'])),
        );
      } catch (e) {
        if (ApiError.from(e).isOffline) return;
      }

      await _prefs.setString(_reviewsKey, jsonEncode(_reviews()..removeAt(0)));
    }
  }

  Future<void> clear() async {
    await _prefs.remove(_progressKey);
    await _prefs.remove(_reviewsKey);
  }
}

final pendingSyncProvider = Provider<PendingSync>((ref) {
  final sync = PendingSync(ref.watch(preferencesProvider), ref.watch(apiProvider));
  // Conexão voltou: envia o que ficou pendente.
  final sub = Connectivity().onConnectivityChanged.listen((results) {
    if (results.any((r) => r != ConnectivityResult.none)) unawaited(sync.flush());
  });
  ref.onDispose(sub.cancel);
  return sync;
});
