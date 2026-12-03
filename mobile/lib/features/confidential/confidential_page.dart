import 'dart:async';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:material_ui/material_ui.dart';
import 'package:pdfrx/pdfrx.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/cache/cached.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';
import '../../core/widgets/common.dart';
import '../reader/listening.dart';
import '../reader/reader_page.dart';
import '../reader/sentences.dart';
import 'screen_guard.dart';

/// Termo do modo sigiloso e o último aceite. Fica no cache do aparelho para abrir sem internet
/// (o cache é apagado ao sair da conta).
final confidentialTermProvider = FutureProvider.autoDispose<ConfidentialTermResponse>((ref) async {
  final result = await fetchCached(
    cache: ref.read(cacheProvider),
    key: 'termo-sigiloso',
    fetch: () => ref.read(apiProvider).account.getApiV1AccountTermsConfidentialMode(),
    toJson: (v) => v.toJson(),
    fromJson: (j) => ConfidentialTermResponse.fromJson(j! as Map<String, Object?>),
  );
  return result.value;
});

/// Modo sigiloso: abre um PDF do aparelho sem enviar ao servidor, para ler e ouvir.
/// IA, busca, destaques, estudo, MP3 e exportação não existem aqui, porque dependem do documento no servidor.
class ConfidentialPage extends ConsumerStatefulWidget {
  const ConfidentialPage({super.key});

  @override
  ConsumerState<ConfidentialPage> createState() => _ConfidentialPageState();
}

class _ConfidentialPageState extends ConsumerState<ConfidentialPage> {
  bool _asked = false;
  bool _opening = false;

  @override
  Widget build(BuildContext context) {
    final term = ref.watch(confidentialTermProvider);
    ref.listen(confidentialTermProvider, (_, next) {
      final value = next.value;
      if (value != null && value.needsAcceptance && !_asked) {
        _asked = true;
        WidgetsBinding.instance.addPostFrameCallback((_) => _askTerm(value));
      }
    });
    return Scaffold(
      appBar: AppBar(title: const Text('Modo sigiloso')),
      body: term.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(confidentialTermProvider)),
        data: (t) => ListView(
          padding: const EdgeInsets.all(16),
          children: [
            const Text('Para ler e ouvir um PDF que não pode sair deste aparelho.'),
            const SizedBox(height: 12),
            const _Point('O arquivo não é enviado ao servidor e não fica guardado na sua conta nem no app.'),
            const _Point('Sem IA, busca, destaques, estudo, MP3 e exportação: tudo isso precisa do documento no servidor.'),
            const _Point('O "Ouvir" usa só vozes que funcionam sem internet.'),
            _Point(
              defaultTargetPlatform == TargetPlatform.iOS
                  ? 'No iPhone não dá para bloquear a captura de tela; o app avisa quando detecta uma.'
                  : 'No Android, capturas e gravação de tela ficam bloqueadas com o documento aberto.',
            ),
            const SizedBox(height: 16),
            if (t.needsAcceptance)
              FilledButton(onPressed: () => _askTerm(t), child: const Text('Ler o termo'))
            else ...[
              Text(
                'Você aceitou o termo (versão ${t.acceptedVersion}) em ${_date(t.acceptedAt)}.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
              const SizedBox(height: 12),
              FilledButton.icon(
                onPressed: _opening ? null : _pick,
                icon: _opening
                    ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
                    : const Icon(Icons.lock_outline),
                label: const Text('Escolher PDF do aparelho'),
              ),
            ],
          ],
        ),
      ),
    );
  }

  Future<void> _askTerm(ConfidentialTermResponse term) async {
    final accepted = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (c) => AlertDialog(
        title: Text(term.title),
        content: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              if (term.acceptedVersion != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Text('O termo mudou desde o seu último aceite (versão ${term.acceptedVersion}).'),
                ),
              GptMarkdown(term.text),
              const SizedBox(height: 8),
              Text('Versão ${term.version}. O aceite fica registrado na sua conta com a data e o aparelho.'),
            ],
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Agora não')),
          FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Li e aceito')),
        ],
      ),
    );
    if (!mounted) return;
    if (accepted != true) {
      context.pop();
      return;
    }

    try {
      await ref.read(apiProvider).account.postApiV1AccountTermsConfidentialModeAcceptances(body: AcceptTermRequest(version: term.version));
      _asked = false;
      ref.invalidate(confidentialTermProvider);
    } catch (e) {
      if (!mounted) return;
      final error = ApiError.from(e);
      if (error.status == 409) {
        showMessage(context, 'O termo foi atualizado. Leia a nova versão.');
        _asked = false;
        ref.invalidate(confidentialTermProvider);
      } else {
        showMessage(context, error.isOffline ? 'Para aceitar o termo, é preciso estar com internet.' : error.message);
      }
    }
  }

  Future<void> _pick() async {
    setState(() => _opening = true);
    try {
      final file = (await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['pdf'])).firstOrNull;
      if (file == null || !mounted) return;
      final bytes = await file.readAsBytes();
      // O seletor copia o arquivo para a pasta temporária do app: apaga a cópia, o PDF fica só na memória.
      unawaited(FilePicker.clearTemporaryFiles().catchError((_) {}));
      final name = file.name.replaceFirst(RegExp(r'\.pdf$', caseSensitive: false), '');
      if (!mounted) return;
      await Navigator.of(context).push(
        MaterialPageRoute<void>(
          builder: (_) => ConfidentialReader(name: name, bytes: bytes),
        ),
      );
    } catch (e) {
      if (mounted) showMessage(context, 'O arquivo não pôde ser aberto. Confira se é um PDF válido.');
    } finally {
      if (mounted) setState(() => _opening = false);
    }
  }
}

String _date(DateTime? at) {
  if (at == null) return '';
  final local = at.toLocal();
  String two(int n) => n.toString().padLeft(2, '0');
  return '${two(local.day)}/${two(local.month)}/${local.year}';
}

class _Point extends StatelessWidget {
  const _Point(this.text);

  final String text;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 4),
    child: Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text('•  '),
        Expanded(child: Text(text)),
      ],
    ),
  );
}

/// Texto das páginas lido do PDF no próprio aparelho (pdfrx), sem a API.
class LocalPdfText implements PageTextSource {
  LocalPdfText(this._document);

  final Future<PdfDocument> _document;
  final _pages = <int, List<String>>{};

  @override
  Future<List<String>> sentencesOf(int page) async {
    final cached = _pages[page];
    if (cached != null) {
      return cached;
    }
    final document = await _document;
    if (page < 1 || page > document.pages.length) return const [];
    final text = await document.pages[page - 1].loadText();
    return _pages[page] = splitSentences(text?.fullText ?? '');
  }
}

/// Leitor do modo sigiloso: PDF na memória, tela protegida, "Ouvir" só com voz do aparelho.
class ConfidentialReader extends ConsumerStatefulWidget {
  const ConfidentialReader({super.key, required this.name, required this.bytes, this.guard});

  final String name;
  final Uint8List bytes;
  final ScreenGuard? guard;

  @override
  ConsumerState<ConfidentialReader> createState() => _ConfidentialReaderState();
}

class _ConfidentialReaderState extends ConsumerState<ConfidentialReader> {
  final _controller = PdfViewerController();
  late final ScreenGuard _guard = widget.guard ?? ScreenGuard();
  // Nome único por arquivo: o pdfrx usa o nome para reaproveitar documentos abertos.
  late final String _source = 'sigiloso-${identityHashCode(widget.bytes)}';
  late final Future<PdfDocument> _document = PdfDocument.openData(widget.bytes, sourceName: _source);
  late final LocalPdfText _texts = LocalPdfText(_document);
  StreamSubscription<String>? _events;
  String? _protection;
  bool _recording = false;
  int _page = 1;
  int _pageCount = 0;

  @override
  void initState() {
    super.initState();
    unawaited(_guard.protect(true).then((p) => mounted ? setState(() => _protection = p) : null));
    _events = _guard.events.listen(_onScreenEvent);
    unawaited(_document.then((d) => mounted ? setState(() => _pageCount = d.pages.length) : null));
  }

  @override
  void dispose() {
    unawaited(_guard.protect(false));
    unawaited(_events?.cancel());
    unawaited(_document.then((d) => d.dispose()).catchError((_) {}));
    super.dispose();
  }

  void _onScreenEvent(String event) {
    if (!mounted) return;
    if (event == 'captura') {
      showMessage(context, 'Captura de tela detectada. Este documento é sigiloso.');
    } else {
      setState(() => _recording = event == 'gravando');
    }
  }

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(
        title: Text(widget.name, maxLines: 1, overflow: TextOverflow.ellipsis),
        actions: [
          if (_pageCount > 0) Center(child: Text('$_page / $_pageCount')),
          const Padding(
            padding: EdgeInsets.symmetric(horizontal: 12),
            child: Tooltip(message: 'Documento sigiloso: não sai do aparelho', child: Icon(Icons.lock_outline)),
          ),
        ],
      ),
      body: Column(
        children: [
          if (_recording)
            MaterialBanner(
              backgroundColor: colors.errorContainer,
              content: const Text('A tela está sendo gravada ou espelhada. Este documento é sigiloso.'),
              actions: const [SizedBox.shrink()],
            ),
          if (_protection == null && !kIsWeb && defaultTargetPlatform == TargetPlatform.android)
            const MaterialBanner(content: Text('Não foi possível bloquear capturas de tela.'), actions: [SizedBox.shrink()]),
          Expanded(
            // Durante a gravação no iPhone, o conteúdo some da tela.
            child: _recording
                ? const Center(child: Text('Conteúdo escondido enquanto a tela é gravada.'))
                : PdfViewer.data(
                    widget.bytes,
                    sourceName: _source,
                    controller: _controller,
                    params: PdfViewerParams(
                      onPageChanged: (p) {
                        if (p != null) setState(() => _page = p);
                      },
                    ),
                  ),
          ),
          if (_pageCount > 0)
            ListenBar(
              args: (documentId: 'sigiloso', pageCount: _pageCount, source: _texts),
              currentPage: _page,
              onFollow: (p) => _controller.goToPage(pageNumber: p),
            ),
        ],
      ),
    );
  }
}
