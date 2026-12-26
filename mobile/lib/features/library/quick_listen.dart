import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/providers.dart';
import '../../core/sync/pending_sync.dart';
import '../reader/listening.dart';
import '../reader/reader_page.dart';

/// Documento que está tocando direto da biblioteca (sem abrir o leitor).
class QuickListenController extends Notifier<DocumentResponse?> {
  @override
  DocumentResponse? build() => null;

  /// Começa a ouvir de onde a pessoa parou (progresso guardado no aparelho ou no servidor).
  Future<void> start(DocumentResponse doc) async {
    final previous = state;
    if (previous != null && previous.id != doc.id) await ref.read(listeningProvider(_args(previous)).notifier).stop();
    state = doc;
    var page = 1;
    var sentence = 0;
    final local = ref.read(pendingSyncProvider).localProgress(doc.id);
    if (local != null) {
      page = local.page;
      sentence = local.sentence ?? 0;
    } else {
      try {
        final progress = await ref.read(apiProvider).reading.getApiV1DocumentsByDocumentIdProgress(documentId: doc.id);
        page = progress.currentPage;
        sentence = progress.listeningSentence ?? 0;
      } catch (_) {
        // Sem internet: começa do início.
      }
    }
    if (state?.id != doc.id) return;
    unawaited(ref.read(listeningProvider(_args(doc)).notifier).play(page: page, sentence: sentence));
  }

  /// Para a leitura e fecha a barra.
  Future<void> close() async {
    final doc = state;
    if (doc == null) return;
    await ref.read(listeningProvider(_args(doc)).notifier).stop();
    state = null;
  }
}

ListeningArgs _args(DocumentResponse doc) => (documentId: doc.id, pageCount: doc.pageCount ?? 0, source: null);

final quickListenProvider = NotifierProvider<QuickListenController, DocumentResponse?>(QuickListenController.new);

/// Dá para ouvir quando o documento está pronto e tem páginas.
bool canQuickListen(DocumentResponse doc) => doc.status == 'Ready' && (doc.pageCount ?? 0) > 0;

/// Barra embaixo da biblioteca com o documento que está tocando: título, abrir e os controles do "Ouvir".
class QuickListenBar extends ConsumerWidget {
  const QuickListenBar({super.key, required this.doc});

  final DocumentResponse doc;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final args = _args(doc);
    final listening = ref.watch(listeningProvider(args));
    final colors = Theme.of(context).colorScheme;
    return Material(
      color: colors.surfaceContainer,
      elevation: 3,
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 4, 4, 0),
            child: Row(
              children: [
                Icon(Icons.headphones, size: 18, color: colors.primary),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(doc.title, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.titleSmall),
                ),
                TextButton(onPressed: () => context.push('/documentos/${doc.id}'), child: const Text('Abrir')),
                IconButton(
                  tooltip: 'Fechar',
                  icon: const Icon(Icons.close),
                  onPressed: () => ref.read(quickListenProvider.notifier).close(),
                ),
              ],
            ),
          ),
          ListenBar(args: args, currentPage: listening.page, startSentence: listening.sentence, onFollow: (_) {}),
        ],
      ),
    );
  }
}
