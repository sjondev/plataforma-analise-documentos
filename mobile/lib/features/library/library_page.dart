import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/format.dart';
import '../../core/widgets/common.dart';
import 'library_audio.dart';
import 'library_controller.dart';
import 'quick_listen.dart';
import 'upload.dart';

class LibraryPage extends ConsumerStatefulWidget {
  const LibraryPage({super.key});

  @override
  ConsumerState<LibraryPage> createState() => _LibraryPageState();
}

class _LibraryPageState extends ConsumerState<LibraryPage> {
  final _scroll = ScrollController();

  @override
  void initState() {
    super.initState();
    _scroll.addListener(() {
      if (_scroll.position.pixels > _scroll.position.maxScrollExtent - 400) {
        ref.read(libraryProvider.notifier).loadMore();
      }
    });
  }

  @override
  void dispose() {
    _scroll.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(libraryProvider);
    // Botão "Baixar áudio" das linhas: avisa quando um áudio pedido fica pronto.
    listenLibraryAudios(ref, context, (id) => state.items.where((d) => d.id == id).firstOrNull?.title ?? 'documento');
    final controller = ref.read(libraryProvider.notifier);
    final listening = ref.watch(quickListenProvider);
    return Scaffold(
      appBar: AppBar(
        title: const Text('Biblioteca'),
        actions: [
          IconButton(
            tooltip: 'Modo sigiloso: ler um PDF sem enviar ao servidor',
            icon: const Icon(Icons.lock_outline),
            onPressed: () => context.push('/sigiloso'),
          ),
        ],
        bottom: PreferredSize(
          preferredSize: const Size.fromHeight(112),
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
            child: Column(
              children: [
                SearchBar(
                  hintText: 'Buscar por título ou texto',
                  leading: const Icon(Icons.search),
                  onChanged: controller.setSearch,
                  elevation: const WidgetStatePropertyAll(0),
                ),
                const SizedBox(height: 8),
                Align(
                  alignment: Alignment.centerLeft,
                  child: SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: Row(
                      children: [
                        for (final (filter, label) in const [
                          (LibraryFilter.all, 'Todos'),
                          (LibraryFilter.favorites, 'Favoritos'),
                          (LibraryFilter.failed, 'Com falha'),
                        ])
                          Padding(
                            padding: const EdgeInsets.only(right: 8),
                            child: ChoiceChip(
                              label: Text(label),
                              selected: state.filter == filter,
                              onSelected: (_) => controller.setFilter(filter),
                            ),
                          ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: state.savedAt != null ? null : () => pickAndUpload(context, ref),
        icon: const Icon(Icons.upload_file),
        label: const Text('Enviar PDF'),
      ),
      body: Column(
        children: [
          if (state.savedAt != null) OfflineBanner(savedAt: state.savedAt!),
          Expanded(child: _body(state, controller)),
        ],
      ),
      // Na barra de baixo, o botão "Enviar PDF" sobe junto e não cobre os controles do Ouvir.
      bottomNavigationBar: listening == null ? null : QuickListenBar(doc: listening),
    );
  }

  Widget _body(LibraryState state, LibraryController controller) {
    if (state.loading && state.items.isEmpty) return const Center(child: CircularProgressIndicator());
    if (state.error != null && state.items.isEmpty) return ErrorView(error: state.error!, onRetry: controller.load);
    if (state.items.isEmpty) {
      return EmptyView(
        icon: Icons.folder_open,
        title: state.search.isEmpty && state.filter == LibraryFilter.all ? 'Sua biblioteca está vazia' : 'Nada encontrado',
        message: state.search.isEmpty && state.filter == LibraryFilter.all ? 'Envie um PDF para começar.' : null,
      );
    }

    return RefreshIndicator(
      onRefresh: controller.load,
      child: ListView.separated(
        controller: _scroll,
        physics: const AlwaysScrollableScrollPhysics(),
        padding: const EdgeInsets.only(bottom: 96),
        itemCount: state.items.length + (state.loadingMore ? 1 : 0),
        separatorBuilder: (_, _) => const Divider(height: 1),
        itemBuilder: (context, index) {
          if (index >= state.items.length) {
            return const Padding(
              padding: EdgeInsets.all(16),
              child: Center(child: CircularProgressIndicator()),
            );
          }
          return DocumentTile(doc: state.items[index]);
        },
      ),
    );
  }
}

class DocumentTile extends ConsumerWidget {
  const DocumentTile({super.key, required this.doc});

  final DocumentResponse doc;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final status = statusInfo(doc);
    final colors = Theme.of(context).colorScheme;
    final listening = ref.watch(quickListenProvider.select((d) => d?.id == doc.id));
    final details = [pagesLabel(doc.pageCount), formatBytes(doc.sizeBytes), formatWhen(doc.createdAt)].whereType<String>().join(' · ');
    return ListTile(
      leading: Icon(
        doc.status == 'Failed' ? Icons.error_outline : Icons.picture_as_pdf_outlined,
        color: doc.status == 'Failed' ? colors.error : colors.primary,
      ),
      title: Text(doc.title, maxLines: 2, overflow: TextOverflow.ellipsis),
      subtitle: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(details),
          if (status.tone != StatusTone.success)
            Padding(
              padding: const EdgeInsets.only(top: 4),
              child: Row(
                children: [
                  if (status.tone == StatusTone.progress) ...[
                    SizedBox.square(
                      dimension: 12,
                      child: CircularProgressIndicator(strokeWidth: 2, value: doc.progressPercent > 0 ? doc.progressPercent / 100 : null),
                    ),
                    const SizedBox(width: 6),
                  ],
                  Flexible(
                    child: Text(
                      doc.status == 'Failed' && doc.failureReason != null ? '${status.label}: ${doc.failureReason}' : status.label,
                      style: TextStyle(color: status.tone == StatusTone.danger ? colors.error : colors.primary),
                    ),
                  ),
                ],
              ),
            ),
        ],
      ),
      trailing: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (canQuickListen(doc))
            listening
                ? IconButton.filled(
                    tooltip: 'Ouvindo agora. Recomeçar de onde parou',
                    icon: const Icon(Icons.headphones),
                    onPressed: () => ref.read(quickListenProvider.notifier).start(doc),
                  )
                : IconButton.filledTonal(
                    tooltip: 'Ouvir sem abrir',
                    icon: const Icon(Icons.play_arrow),
                    onPressed: () => ref.read(quickListenProvider.notifier).start(doc),
                  ),
          if (doc.status == 'Ready') LibraryAudioButton(documentId: doc.id, title: doc.title),
          IconButton(
            tooltip: doc.isFavorite ? 'Tirar dos favoritos' : 'Favoritar',
            icon: Icon(doc.isFavorite ? Icons.star : Icons.star_border, color: doc.isFavorite ? Colors.amber.shade700 : null),
            onPressed: () => ref.read(libraryProvider.notifier).toggleFavorite(doc).catchError((Object e) {
              if (context.mounted) showError(context, e);
            }),
          ),
        ],
      ),
      onTap: () => context.push('/documentos/${doc.id}'),
    );
  }
}
