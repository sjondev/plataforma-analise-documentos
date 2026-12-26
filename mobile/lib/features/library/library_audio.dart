import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:path_provider/path_provider.dart';
import 'package:share_plus/share_plus.dart';

import '../../core/providers.dart';
import '../../core/widgets/common.dart';

/// Áudio do documento inteiro (GET /audio/library): o que o botão "Baixar áudio" da biblioteca mostra.
@immutable
class LibraryAudio {
  const LibraryAudio({required this.documentId, required this.audioId, required this.status, required this.progressPercent});

  factory LibraryAudio.fromJson(Map<String, dynamic> json) => LibraryAudio(
    documentId: json['documentId'] as String,
    audioId: json['audioId'] as String,
    status: json['status'] as String,
    progressPercent: (json['progressPercent'] as num?)?.toInt() ?? 0,
  );

  final String documentId;
  final String audioId;

  /// Queued, Generating, Ready ou Failed.
  final String status;
  final int progressPercent;

  bool get working => status == 'Queued' || status == 'Generating';
}

/// Áudios da biblioteca, por documento. Enquanto algum é gerado, atualiza a cada 5 s.
class LibraryAudiosController extends AsyncNotifier<Map<String, LibraryAudio>> {
  Timer? _timer;

  /// Documentos em que a pessoa pediu o áudio por este botão: avisa quando ficar pronto.
  final Set<String> requested = {};

  /// Chamado quando um áudio pedido fica pronto (a tela mostra o aviso com "Baixar").
  void Function(String documentId)? onReady;

  @override
  Future<Map<String, LibraryAudio>> build() async {
    ref.onDispose(() => _timer?.cancel());
    return _load();
  }

  Future<Map<String, LibraryAudio>> _load() async {
    final response = await ref.read(dioProvider).get<List<dynamic>>('/api/v1/audio/library');
    final audios = {
      for (final item in response.data ?? const <dynamic>[])
        if (item is Map<String, dynamic>) (item['documentId'] as String): LibraryAudio.fromJson(item),
    };
    for (final audio in audios.values) {
      if (audio.status == 'Ready' && requested.remove(audio.documentId)) onReady?.call(audio.documentId);
      if (audio.status == 'Failed') requested.remove(audio.documentId);
    }
    _timer?.cancel();
    if (audios.values.any((a) => a.working)) _timer = Timer(const Duration(seconds: 5), refresh);
    return audios;
  }

  Future<void> refresh() async {
    try {
      state = AsyncData(await _load());
    } catch (_) {
      // Sem internet: mantém o que tinha.
    }
  }

  /// Pede o MP3 do documento inteiro com a voz padrão (ou tenta de novo um que falhou).
  Future<void> generate(String documentId) async {
    final failed = state.value?[documentId];
    final dio = ref.read(dioProvider);
    requested.add(documentId);
    if (failed != null && failed.status == 'Failed') {
      await dio.post<void>('/api/v1/documents/$documentId/audios/${failed.audioId}/retry');
    } else {
      await dio.post<void>('/api/v1/documents/$documentId/audios', data: const <String, Object?>{});
    }
    await refresh();
  }

  /// Baixa o MP3 e abre o "Compartilhar" do aparelho para salvar onde quiser (Arquivos, Drive, WhatsApp...).
  Future<void> download(LibraryAudio audio, String title) async {
    final dir = await getTemporaryDirectory();
    final safe = title.replaceAll(RegExp(r'[\\/:*?"<>|]'), ' ').trim();
    final path = '${dir.path}/${safe.isEmpty ? 'audio' : safe}.mp3';
    await ref
        .read(dioProvider)
        .download(
          '/api/v1/documents/${audio.documentId}/audios/${audio.audioId}/file',
          path,
          options: Options(receiveTimeout: const Duration(minutes: 10)),
        );
    await SharePlus.instance.share(
      ShareParams(
        files: [XFile(path, mimeType: 'audio/mpeg')],
        title: title,
      ),
    );
  }
}

final libraryAudiosProvider = AsyncNotifierProvider<LibraryAudiosController, Map<String, LibraryAudio>>(LibraryAudiosController.new);

/// Botão "Baixar áudio" da biblioteca, ao lado do play: baixa o MP3 pronto, pede um novo ou mostra o andamento.
class LibraryAudioButton extends ConsumerWidget {
  const LibraryAudioButton({super.key, required this.documentId, required this.title});

  final String documentId;
  final String title;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final audio = ref.watch(libraryAudiosProvider.select((s) => s.value?[documentId]));
    final controller = ref.read(libraryAudiosProvider.notifier);
    if (kIsWeb) return const SizedBox.shrink();

    if (audio != null && audio.working) {
      final value = audio.status == 'Generating' && audio.progressPercent > 0 ? audio.progressPercent / 100 : null;
      return Tooltip(
        message: 'Gerando o áudio${value != null ? ': ${audio.progressPercent}%' : ''}. Avisamos quando ficar pronto.',
        child: Semantics(
          label: 'Gerando o áudio de $title',
          value: value != null ? '${audio.progressPercent}%' : null,
          child: SizedBox.square(
            dimension: 48,
            child: Center(
              child: SizedBox.square(dimension: 24, child: CircularProgressIndicator(strokeWidth: 3, value: value)),
            ),
          ),
        ),
      );
    }

    if (audio != null && audio.status == 'Ready') {
      return IconButton.filledTonal(
        tooltip: 'Baixar o áudio (MP3)',
        icon: const Icon(Icons.download),
        onPressed: () => controller.download(audio, title).catchError((Object e) {
          if (context.mounted) showError(context, e);
        }),
      );
    }

    return IconButton(
      tooltip: 'Gerar e baixar o áudio (MP3)',
      icon: const Icon(Icons.download_outlined),
      onPressed: () async {
        showMessage(context, 'Gerando o áudio de "$title". Avisamos quando ficar pronto.');
        try {
          await controller.generate(documentId);
        } catch (e) {
          if (context.mounted) showError(context, e);
        }
      },
    );
  }
}

/// Avisa (com o botão "Baixar") quando um áudio pedido pela biblioteca fica pronto. Usar uma vez na biblioteca.
void listenLibraryAudios(WidgetRef ref, BuildContext context, String Function(String documentId) titleOf) {
  final controller = ref.read(libraryAudiosProvider.notifier);
  controller.onReady = (documentId) {
    if (!context.mounted) return;
    final audio = ref.read(libraryAudiosProvider).value?[documentId];
    final title = titleOf(documentId);
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(
        SnackBar(
          content: Text('O áudio de "$title" está pronto.'),
          duration: const Duration(seconds: 10),
          action: audio == null
              ? null
              : SnackBarAction(
                  label: 'Baixar',
                  onPressed: () => controller.download(audio, title).catchError((Object e) {
                    if (context.mounted) showError(context, e);
                  }),
                ),
        ),
      );
  };
}
