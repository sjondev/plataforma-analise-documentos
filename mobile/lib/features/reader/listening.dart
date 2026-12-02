import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_tts/flutter_tts.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/cache/cached.dart';
import '../../core/cache/json_cache.dart';
import '../../core/providers.dart';
import '../../core/sync/pending_sync.dart';
import 'sentences.dart';

enum ListeningStatus { stopped, loading, playing, paused }

class ListeningState {
  const ListeningState({
    this.status = ListeningStatus.stopped,
    this.page = 1,
    this.sentence = 0,
    this.text = '',
    this.rate = 1.0,
    this.notice,
  });

  final ListeningStatus status;
  final int page;
  final int sentence;

  /// Frase sendo lida agora (aparece na barra do "Ouvir").
  final String text;
  final double rate;
  final String? notice;

  ListeningState copyWith({
    ListeningStatus? status,
    int? page,
    int? sentence,
    String? text,
    double? rate,
    String? notice,
    bool clearNotice = false,
  }) => ListeningState(
    status: status ?? this.status,
    page: page ?? this.page,
    sentence: sentence ?? this.sentence,
    text: text ?? this.text,
    rate: rate ?? this.rate,
    notice: clearNotice ? null : (notice ?? this.notice),
  );
}

/// De onde vem o texto de cada página, já dividido em frases.
abstract interface class PageTextSource {
  Future<List<String>> sentencesOf(int page);
}

/// Texto das páginas, em blocos de 50 (GET /documents/{id}/pages), guardado no aparelho para ouvir sem internet.
class PageTexts implements PageTextSource {
  PageTexts(this._ref, this.documentId);

  final Ref _ref;
  final String documentId;
  final _blocks = <int, Future<List<PageResponse>>>{};

  static const blockSize = 50;

  @override
  Future<List<String>> sentencesOf(int page) async {
    final start = ((page - 1) ~/ blockSize) * blockSize + 1;
    final pages = await (_blocks[start] ??= _load(start));
    final match = pages.where((p) => p.number == page).firstOrNull;
    return splitSentences(match?.text ?? '');
  }

  Future<List<PageResponse>> _load(int from) => loadPageBlock(_ref.read(cacheProvider), _ref.read(apiProvider), documentId, from);
}

/// Um bloco de 50 páginas de texto, da API ou (sem internet) do que ficou guardado no aparelho.
Future<List<PageResponse>> loadPageBlock(JsonCache cache, ApiClient api, String documentId, int from) async {
  final result = await fetchCached(
    cache: cache,
    key: 'pages:$documentId:$from',
    fetch: () => api.documents.getApiV1DocumentsByIdPages(id: documentId, from: from, to: from + PageTexts.blockSize - 1),
    toJson: (v) => v.map((p) => p.toJson()).toList(),
    fromJson: (j) => (j! as List).map((p) => PageResponse.fromJson(p as Map<String, Object?>)).toList(),
  );
  return result.value;
}

/// Escolhe uma voz em português que funciona sem internet (Android informa `network_required`; no iPhone
/// todas as vozes são do aparelho). Vozes online mandam o texto para um servidor: no modo sigiloso, não servem.
Map<String, String>? pickLocalVoice(List<Object?> voices) {
  final candidates = voices
      .whereType<Map<Object?, Object?>>()
      .map((v) => v.map((k, value) => MapEntry('$k', '$value')))
      .where((v) => (v['locale'] ?? '').toLowerCase().replaceAll('_', '-').startsWith('pt'))
      .where((v) => v['network_required'] != '1' && !(v['features'] ?? '').contains('notInstalled'))
      .toList();
  if (candidates.isEmpty) return null;
  int score(Map<String, String> v) => v['locale']!.toLowerCase().replaceAll('_', '-') == 'pt-br' ? 1 : 0;
  candidates.sort((a, b) => score(b) - score(a));
  final voice = candidates.first;
  return {
    'name': voice['name'] ?? '',
    'locale': voice['locale'] ?? '',
    if (voice['identifier'] != null) 'identifier': voice['identifier']!,
  };
}

/// "Ouvir": lê o texto do documento em voz alta com a voz do próprio aparelho (português do Brasil),
/// frase por frase, e guarda a página e a frase no progresso para continuar de onde parou.
/// Com um [ListeningArgs.source] próprio (modo sigiloso), o texto vem do PDF no aparelho, o progresso não é
/// enviado e só vozes que funcionam sem internet são usadas.
class ListeningController extends Notifier<ListeningState> {
  ListeningController(this.documentId, this.pageCount, this.source);

  final String documentId;
  final int pageCount;
  final PageTextSource? source;
  late final FlutterTts _tts;
  late final PageTextSource _texts;
  bool _noLocalVoice = false;

  bool get _confidential => source != null;
  int _token = 0;

  /// Avisado quando a leitura muda de página, para o leitor acompanhar.
  void Function(int page)? onPageChanged;

  @override
  ListeningState build() {
    _tts = FlutterTts();
    _texts = source ?? PageTexts(ref, documentId);
    unawaited(_setup());
    ref.onDispose(() {
      _token++;
      unawaited(_tts.stop());
    });
    return const ListeningState();
  }

  Future<void> _setup() async {
    await _tts.awaitSpeakCompletion(true);
    await _tts.setLanguage('pt-BR');
    await _tts.setSpeechRate(_platformRate(state.rate));
    if (_confidential) {
      final voice = pickLocalVoice((await _tts.getVoices as List?) ?? const []);
      if (voice == null) {
        _noLocalVoice = true;
      } else {
        await _tts.setVoice(voice);
      }
    }
  }

  /// No flutter_tts, 0,5 é a velocidade normal no Android e no iPhone.
  double _platformRate(double rate) => (rate * 0.5).clamp(0.1, 1.0);

  Future<void> setRate(double rate) async {
    state = state.copyWith(rate: rate);
    await _tts.setSpeechRate(_platformRate(rate));
  }

  /// Começa a ler a partir de uma página e frase (ou continua de onde pausou).
  Future<void> play({int? page, int? sentence}) async {
    final token = ++_token;
    if (_noLocalVoice) {
      state = state.copyWith(
        status: ListeningStatus.stopped,
        notice: 'Não há voz em português instalada no aparelho. No modo sigiloso, vozes online não são usadas.',
      );
      return;
    }

    var p = page ?? state.page;
    var s = sentence ?? state.sentence;
    state = state.copyWith(status: ListeningStatus.loading, clearNotice: true);
    var skipped = 0;
    try {
      while (token == _token && p <= pageCount) {
        final sentences = await _texts.sentencesOf(p);
        if (token != _token) return;
        if (s >= sentences.length) {
          if (sentences.isEmpty) skipped++;
          p++;
          s = 0;
          if (p <= pageCount) onPageChanged?.call(p);
          continue;
        }

        if (skipped > 0) {
          state = state.copyWith(notice: skipped == 1 ? '1 página sem texto foi pulada.' : '$skipped páginas sem texto foram puladas.');
          skipped = 0;
        }

        state = state.copyWith(status: ListeningStatus.playing, page: p, sentence: s, text: sentences[s]);
        if (!_confidential) unawaited(ref.read(pendingSyncProvider).saveProgress(documentId, p, s));
        await _tts.speak(sentences[s]);
        if (token != _token) return;
        s++;
      }

      if (token == _token) state = state.copyWith(status: ListeningStatus.stopped, text: '', notice: 'Fim do documento.');
    } catch (e) {
      if (token == _token) {
        state = state.copyWith(status: ListeningStatus.stopped, notice: 'Não foi possível carregar o texto. Confira a internet.');
      }
    }
  }

  Future<void> pause() async {
    _token++;
    await _tts.stop();
    state = state.copyWith(status: ListeningStatus.paused);
  }

  Future<void> stop() async {
    _token++;
    await _tts.stop();
    state = state.copyWith(status: ListeningStatus.stopped, text: '');
  }

  /// Volta ou avança uma frase.
  Future<void> skip(int delta) async {
    final next = state.sentence + delta;
    if (next >= 0) return play(page: state.page, sentence: next);
    if (state.page > 1) {
      final previous = await _texts.sentencesOf(state.page - 1);
      return play(page: state.page - 1, sentence: previous.isEmpty ? 0 : previous.length - 1);
    }

    return play(page: state.page, sentence: 0);
  }

  /// Posição inicial vinda do progresso salvo (sem começar a ler).
  void position(int page, int sentence) {
    if (state.status == ListeningStatus.stopped || state.status == ListeningStatus.paused) {
      state = state.copyWith(page: page, sentence: sentence);
    }
  }
}

typedef ListeningArgs = ({String documentId, int pageCount, PageTextSource? source});

final listeningProvider = NotifierProvider.autoDispose.family<ListeningController, ListeningState, ListeningArgs>(
  (args) => ListeningController(args.documentId, args.pageCount, args.source),
);
