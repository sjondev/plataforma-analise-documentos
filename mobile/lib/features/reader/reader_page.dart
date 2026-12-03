import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:pdfrx/pdfrx.dart';

import '../../core/providers.dart';
import '../../core/sync/pending_sync.dart';
import '../../core/widgets/common.dart';
import '../document/document_providers.dart';
import '../library/quick_listen.dart';
import 'listening.dart';

/// Leitor do PDF com a função "Ouvir". Abre na página salva (ou na pedida pelo link `?pagina=N`)
/// e salva o progresso enquanto a pessoa lê. O PDF fica no aparelho para abrir sem internet.
class ReaderPage extends ConsumerStatefulWidget {
  const ReaderPage({super.key, required this.id, this.page});

  final String id;
  final int? page;

  @override
  ConsumerState<ReaderPage> createState() => _ReaderPageState();
}

class _ReaderPageState extends ConsumerState<ReaderPage> {
  final _controller = PdfViewerController();
  final _cancel = CancelToken();
  String? _path;
  Uint8List? _bytes;
  double _progress = 0;
  Object? _error;
  int _page = 1;
  int _startPage = 1;
  int? _startSentence;
  Timer? _saveTimer;

  @override
  void initState() {
    super.initState();
    unawaited(_open());
  }

  @override
  void dispose() {
    _cancel.cancel();
    _saveTimer?.cancel();
    super.dispose();
  }

  Future<void> _open() async {
    setState(() => _error = null);
    try {
      // Onde parou: o que ainda não foi enviado (offline) vale mais que o do servidor.
      final local = ref.read(pendingSyncProvider).localProgress(widget.id);
      if (local != null) {
        _startPage = local.page;
        _startSentence = local.sentence;
      } else {
        try {
          final progress = await ref.read(apiProvider).reading.getApiV1DocumentsByDocumentIdProgress(documentId: widget.id);
          _startPage = progress.currentPage;
          _startSentence = progress.listeningSentence;
        } catch (_) {
          // Sem internet: abre na primeira página.
        }
      }

      if (widget.page != null) {
        _startPage = widget.page!;
        _startSentence = null;
      }

      _page = _startPage;
      final files = ref.read(documentFilesProvider);
      if (kIsWeb) {
        final bytes = await files.download(widget.id);
        if (mounted) setState(() => _bytes = bytes);
      } else {
        final path = await files.ensure(
          widget.id,
          cancel: _cancel,
          onProgress: (p) {
            if (mounted) setState(() => _progress = p);
          },
        );
        if (mounted) setState(() => _path = path);
      }
    } catch (e) {
      if (mounted && !(e is DioException && CancelToken.isCancel(e))) setState(() => _error = e);
    }
  }

  void _onPageChanged(int? page) {
    if (page == null || page == _page) return;
    setState(() => _page = page);
    _saveTimer?.cancel();
    // O "Ouvir" salva a própria posição; aqui salva a página que a pessoa está lendo.
    _saveTimer = Timer(const Duration(seconds: 2), () => unawaited(ref.read(pendingSyncProvider).saveProgress(widget.id, page, null)));
  }

  @override
  Widget build(BuildContext context) {
    final doc = ref.watch(documentProvider(widget.id)).value?.value;
    final pageCount = doc?.pageCount ?? 0;
    return Scaffold(
      appBar: AppBar(
        title: Text(doc?.title ?? 'Leitor', maxLines: 1, overflow: TextOverflow.ellipsis),
        actions: [if (pageCount > 0) TextButton(onPressed: () => _askPage(pageCount), child: Text('$_page / $pageCount'))],
      ),
      body: Column(
        children: [
          Expanded(child: _viewer()),
          if (doc != null && pageCount > 0)
            ListenBar(
              args: (documentId: widget.id, pageCount: pageCount, source: null),
              currentPage: _page,
              startSentence: _startPage == _page ? _startSentence : null,
              onFollow: (p) => _controller.goToPage(pageNumber: p),
            ),
        ],
      ),
    );
  }

  Widget _viewer() {
    if (_error != null) return ErrorView(error: _error!, onRetry: _open);
    final params = PdfViewerParams(
      onPageChanged: _onPageChanged,
      loadingBannerBuilder: (context, bytesDownloaded, totalBytes) => const Center(child: CircularProgressIndicator()),
    );
    if (_path != null) return PdfViewer.file(_path!, controller: _controller, initialPageNumber: _startPage, params: params);
    if (_bytes != null) {
      return PdfViewer.data(_bytes!, sourceName: widget.id, controller: _controller, initialPageNumber: _startPage, params: params);
    }

    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          SizedBox(width: 200, child: LinearProgressIndicator(value: _progress > 0 ? _progress : null)),
          const SizedBox(height: 8),
          Text(_progress > 0 ? 'Baixando o PDF… ${(_progress * 100).round()}%' : 'Abrindo o PDF…'),
        ],
      ),
    );
  }

  Future<void> _askPage(int pageCount) async {
    final input = TextEditingController(text: '$_page');
    final page = await showDialog<int>(
      context: context,
      builder: (c) => AlertDialog(
        title: const Text('Ir para a página'),
        content: TextField(
          controller: input,
          keyboardType: TextInputType.number,
          autofocus: true,
          decoration: InputDecoration(helperText: 'De 1 a $pageCount'),
          onSubmitted: (v) => Navigator.pop(c, int.tryParse(v)),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c), child: const Text('Cancelar')),
          FilledButton(onPressed: () => Navigator.pop(c, int.tryParse(input.text)), child: const Text('Ir')),
        ],
      ),
    );
    if (page != null && page >= 1 && page <= pageCount) await _controller.goToPage(pageNumber: page);
  }
}

/// Barra do "Ouvir" embaixo do leitor (também usada no modo sigiloso).
class ListenBar extends ConsumerStatefulWidget {
  const ListenBar({super.key, required this.args, required this.currentPage, required this.onFollow, this.startSentence});

  final ListeningArgs args;
  final int currentPage;
  final int? startSentence;

  /// O leitor acompanha a página que está sendo lida.
  final void Function(int page) onFollow;

  @override
  ConsumerState<ListenBar> createState() => _ListenBarState();
}

class _ListenBarState extends ConsumerState<ListenBar> {
  static const _rates = [0.75, 1.0, 1.25, 1.5, 2.0];

  @override
  Widget build(BuildContext context) {
    final provider = listeningProvider(widget.args);
    final state = ref.watch(provider);
    final controller = ref.read(provider.notifier)..onPageChanged = widget.onFollow;
    ref.listen(provider.select((s) => s.page), (previous, next) {
      if (previous != next && state.status == ListeningStatus.playing) widget.onFollow(next);
    });
    final playing = state.status == ListeningStatus.playing || state.status == ListeningStatus.loading;
    final colors = Theme.of(context).colorScheme;
    return Material(
      color: colors.surfaceContainer,
      child: SafeArea(
        top: false,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(8, 4, 8, 4),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (state.text.isNotEmpty || state.notice != null)
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                  child: Text(
                    state.text.isNotEmpty ? state.text : state.notice!,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(color: colors.onSurfaceVariant),
                  ),
                ),
              // Botões compactos: são sete e precisam caber em celulares estreitos.
              IconButtonTheme(
                data: const IconButtonThemeData(style: ButtonStyle(visualDensity: VisualDensity.compact)),
                child: Row(
                  children: [
                    IconButton(
                      tooltip: 'Voltar ao início',
                      icon: const Icon(Icons.replay),
                      onPressed: () => controller.play(page: 1, sentence: 0),
                    ),
                    IconButton(
                      tooltip: 'Frase anterior',
                      icon: const Icon(Icons.skip_previous),
                      onPressed: playing ? () => controller.skip(-1) : null,
                    ),
                    IconButton.filled(
                      tooltip: playing ? 'Pausar' : 'Ouvir',
                      icon: Icon(playing ? Icons.pause : Icons.play_arrow),
                      onPressed: () {
                        // Só uma leitura por vez: para o que estiver tocando pela biblioteca (outro documento).
                        final quick = ref.read(quickListenProvider);
                        if (!playing && quick != null && quick.id != widget.args.documentId) {
                          unawaited(ref.read(quickListenProvider.notifier).close());
                        }
                        if (playing) {
                          controller.pause();
                        } else if (state.status == ListeningStatus.paused && state.page == widget.currentPage) {
                          controller.play();
                        } else {
                          // Começa na página que está na tela (na frase salva, se for a página onde parou).
                          controller.play(page: widget.currentPage, sentence: widget.startSentence ?? 0);
                        }
                      },
                    ),
                    IconButton(
                      tooltip: 'Próxima frase',
                      icon: const Icon(Icons.skip_next),
                      onPressed: playing ? () => controller.skip(1) : null,
                    ),
                    IconButton(
                      tooltip: 'Parar',
                      icon: const Icon(Icons.stop),
                      onPressed: state.status == ListeningStatus.stopped ? null : controller.stop,
                    ),
                    const Spacer(),
                    if (state.voices.length > 1)
                      PopupMenuButton<TtsVoice>(
                        tooltip: 'Voz',
                        icon: const Icon(Icons.record_voice_over_outlined),
                        onSelected: controller.setVoice,
                        itemBuilder: (_) => [
                          for (final v in state.voices)
                            CheckedPopupMenuItem(value: v, checked: v.name == state.voice, child: Text(v.label)),
                        ],
                      ),
                    PopupMenuButton<double>(
                      tooltip: 'Velocidade',
                      initialValue: state.rate,
                      onSelected: controller.setRate,
                      itemBuilder: (_) => [for (final r in _rates) PopupMenuItem(value: r, child: Text(_rateLabel(r)))],
                      child: Padding(padding: const EdgeInsets.all(12), child: Text(_rateLabel(state.rate))),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

String _rateLabel(double rate) =>
    '${rate.toStringAsFixed(rate == rate.roundToDouble() ? 0 : 2).replaceFirst(RegExp(r'0$'), '')}x'.replaceAll('.', ',');
