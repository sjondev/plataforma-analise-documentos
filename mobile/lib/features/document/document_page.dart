import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/format.dart';
import '../../core/providers.dart';
import '../../core/widgets/common.dart';
import '../library/library_controller.dart';
import 'document_providers.dart';
import 'keep_offline.dart';

class DocumentPage extends ConsumerWidget {
  const DocumentPage({super.key, required this.id});

  final String id;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final async = ref.watch(documentProvider(id));
    return async.when(
      loading: () => Scaffold(
        appBar: AppBar(),
        body: const Center(child: CircularProgressIndicator()),
      ),
      error: (e, _) => Scaffold(
        appBar: AppBar(),
        body: ErrorView(error: e, onRetry: () => ref.invalidate(documentProvider(id))),
      ),
      data: (cached) => _DocumentView(doc: cached.value, savedAt: cached.savedAt),
    );
  }
}

class _DocumentView extends ConsumerWidget {
  const _DocumentView({required this.doc, this.savedAt});

  final DocumentResponse doc;
  final DateTime? savedAt;

  Future<void> _reprocess(BuildContext context, WidgetRef ref) async {
    try {
      final updated = await ref.read(apiProvider).documents.postApiV1DocumentsByIdReprocess(id: doc.id);
      ref.read(libraryProvider.notifier).upsert(updated);
      ref.invalidate(documentProvider(doc.id));
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }

  Future<void> _reindex(BuildContext context, WidgetRef ref) async {
    try {
      await ref.read(apiProvider).insights.postApiV1DocumentsByDocumentIdIndex(documentId: doc.id);
      ref.invalidate(documentProvider(doc.id));
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }

  Future<void> _delete(BuildContext context, WidgetRef ref) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (c) => AlertDialog(
        title: const Text('Excluir documento?'),
        content: const Text(
          'O PDF, o texto, as análises, os destaques, os flashcards e os questionários dele serão apagados. Não dá para desfazer.',
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Cancelar')),
          FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Excluir')),
        ],
      ),
    );
    if (ok != true) return;
    try {
      await ref.read(apiProvider).documents.deleteApiV1DocumentsById(id: doc.id);
      await ref.read(documentFilesProvider).remove(doc.id);
      ref.read(libraryProvider.notifier).remove(doc.id);
      if (context.mounted) context.pop();
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final status = statusInfo(doc);
    final ready = doc.status == 'Ready';
    final offline = savedAt != null;
    final colors = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(
        title: Text(doc.title, maxLines: 1, overflow: TextOverflow.ellipsis),
        actions: [
          if (!offline)
            PopupMenuButton<String>(
              onSelected: (v) => switch (v) {
                'reprocess' => _reprocess(context, ref),
                'index' => _reindex(context, ref),
                _ => _delete(context, ref),
              },
              itemBuilder: (_) => [
                if (doc.status == 'Failed') const PopupMenuItem(value: 'reprocess', child: Text('Tentar processar de novo')),
                if (doc.status == 'Ready' && (doc.indexStatus == 'Failed' || doc.indexStatus == 'NotStarted'))
                  const PopupMenuItem(value: 'index', child: Text('Preparar busca')),
                const PopupMenuItem(value: 'delete', child: Text('Excluir documento')),
              ],
            ),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: () => ref.refresh(documentProvider(doc.id).future),
        child: ListView(
          children: [
            if (offline) OfflineBanner(savedAt: savedAt!),
            Padding(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(doc.title, style: Theme.of(context).textTheme.titleLarge),
                  const SizedBox(height: 4),
                  Text(
                    [
                      pagesLabel(doc.pageCount),
                      formatBytes(doc.sizeBytes),
                      'enviado ${formatWhen(doc.createdAt)}',
                    ].whereType<String>().join(' · '),
                    style: TextStyle(color: colors.onSurfaceVariant),
                  ),
                  const SizedBox(height: 12),
                  _StatusLine(doc: doc, label: status.label, tone: status.tone),
                  if (ready && doc.pagesFromOcr > 0) _Note('${doc.pagesFromOcr} página(s) lidas por OCR (imagem escaneada).'),
                  if (ready && doc.pagesWithoutText > 0) _Note('${doc.pagesWithoutText} página(s) ficaram sem texto.'),
                  if (ready && doc.indexStatus == 'Indexing') const _Note('Preparando a busca do chat…'),
                  if (ready && doc.indexStatus == 'Failed') const _Note('A busca do chat falhou. Use "Preparar busca" no menu.'),
                  if (ready && doc.visualStatus == 'Running') const _Note('Analisando gráficos e tabelas…'),
                  if (doc.visualStatusReason != null) _Note(doc.visualStatusReason!),
                ],
              ),
            ),
            const Divider(height: 1),
            _Action(
              icon: Icons.chrome_reader_mode_outlined,
              title: 'Ler e ouvir',
              subtitle: ready ? 'Abre o PDF; o "Ouvir" lê o texto em voz alta.' : 'Disponível quando o processamento terminar.',
              enabled: ready,
              onTap: () => context.push('/documentos/${doc.id}/ler'),
            ),
            _Action(
              icon: Icons.forum_outlined,
              title: 'Perguntar',
              subtitle: offline
                  ? 'Precisa de internet.'
                  : ready && doc.indexStatus == 'Indexed'
                  ? 'Respostas com a página de onde vieram.'
                  : 'Disponível quando a busca do documento estiver pronta.',
              enabled: ready && doc.indexStatus == 'Indexed' && !offline,
              onTap: () => context.push('/documentos/${doc.id}/perguntar'),
            ),
            _Action(
              icon: Icons.insights_outlined,
              title: 'Análises',
              subtitle: offline ? 'Mostra as análises salvas no aparelho.' : 'Resumo, análise detalhada, executiva, crítica e mais.',
              enabled: ready,
              onTap: () => context.push('/documentos/${doc.id}/analises'),
            ),
            if (ready && !kIsWeb) _KeepOffline(doc: doc, offline: offline),
            _Action(
              icon: Icons.school_outlined,
              title: 'Estudo',
              subtitle: 'Flashcards e questionários deste documento.',
              enabled: ready,
              onTap: () => context.push('/documentos/${doc.id}/estudo'),
            ),
          ],
        ),
      ),
    );
  }
}

class _StatusLine extends StatelessWidget {
  const _StatusLine({required this.doc, required this.label, required this.tone});

  final DocumentResponse doc;
  final String label;
  final StatusTone tone;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final color = switch (tone) {
      StatusTone.success => Colors.green.shade700,
      StatusTone.danger => colors.error,
      StatusTone.progress => colors.primary,
    };
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Icon(
              switch (tone) {
                StatusTone.success => Icons.check_circle,
                StatusTone.danger => Icons.error,
                StatusTone.progress => Icons.hourglass_top,
              },
              size: 18,
              color: color,
            ),
            const SizedBox(width: 6),
            Text(
              label,
              style: TextStyle(color: color, fontWeight: FontWeight.w600),
            ),
          ],
        ),
        if (tone == StatusTone.progress) ...[
          const SizedBox(height: 8),
          LinearProgressIndicator(value: doc.progressPercent > 0 ? doc.progressPercent / 100 : null),
          const SizedBox(height: 4),
          const Text('Pode fechar o app: o processamento continua no servidor.'),
        ],
        if (tone == StatusTone.danger && doc.failureReason != null) ...[const SizedBox(height: 4), Text(doc.failureReason!)],
      ],
    );
  }
}

class _Note extends StatelessWidget {
  const _Note(this.text);

  final String text;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(top: 6),
    child: Text(text, style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant)),
  );
}

class _Action extends StatelessWidget {
  const _Action({required this.icon, required this.title, required this.subtitle, required this.enabled, required this.onTap});

  final IconData icon;
  final String title;
  final String subtitle;
  final bool enabled;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => ListTile(
    enabled: enabled,
    leading: Icon(icon),
    title: Text(title),
    subtitle: Text(subtitle),
    trailing: const Icon(Icons.chevron_right),
    onTap: enabled ? onTap : null,
  );
}

/// "Guardar no aparelho": PDF e texto de todas as páginas, para ler e ouvir sem internet.
class _KeepOffline extends ConsumerStatefulWidget {
  const _KeepOffline({required this.doc, required this.offline});

  final DocumentResponse doc;
  final bool offline;

  @override
  ConsumerState<_KeepOffline> createState() => _KeepOfflineState();
}

class _KeepOfflineState extends ConsumerState<_KeepOffline> {
  double? _progress;

  Future<void> _keep() async {
    setState(() => _progress = 0);
    try {
      await keepOffline(ref, widget.doc, (p) {
        if (mounted) setState(() => _progress = p);
      });
      if (mounted) showMessage(context, 'Guardado no aparelho: dá para ler e ouvir sem internet.');
    } catch (e) {
      if (mounted) showMessage(context, 'Não foi possível guardar: ${ApiError.from(e).message}');
    } finally {
      if (mounted) setState(() => _progress = null);
    }
  }

  @override
  Widget build(BuildContext context) {
    final kept = ref.watch(keptOfflineProvider(widget.doc.id)).value ?? false;
    if (_progress != null) {
      return ListTile(
        leading: const Icon(Icons.download_outlined),
        title: const Text('Guardando no aparelho…'),
        subtitle: LinearProgressIndicator(value: _progress),
      );
    }
    return ListTile(
      leading: Icon(kept ? Icons.download_done : Icons.download_outlined),
      title: Text(kept ? 'Guardado no aparelho' : 'Guardar no aparelho'),
      subtitle: Text(kept ? 'Lê e ouve sem internet. Toque para remover.' : 'PDF e texto das páginas, para ler e ouvir sem internet.'),
      enabled: kept || !widget.offline,
      onTap: kept ? () => forgetOffline(ref, widget.doc.id) : (widget.offline ? null : _keep),
    );
  }
}
