import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/format.dart';
import '../../core/providers.dart';
import '../../core/widgets/common.dart';
import '../document/document_providers.dart';
import 'study_providers.dart';

/// Estudo de um documento: revisar flashcards, gerar flashcards e questionários com a IA e responder questionários.
class StudyPage extends ConsumerWidget {
  const StudyPage({super.key, required this.documentId});

  final String documentId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final due = ref.watch(dueCardsProvider(documentId));
    final quizzes = ref.watch(quizzesProvider(documentId));
    final generations = ref.watch(generationsProvider(documentId)).value ?? const [];
    final running = generations.where((g) => g.status == 'Queued' || g.status == 'Running').toList();
    final failed = generations.where((g) => g.status == 'Failed').take(1).toList();
    final offline = (due.value?.fromCache ?? false) || (quizzes.value?.fromCache ?? false);
    final ai = ref.watch(aiStatusProvider).value;
    final aiReady = !offline && ai?.configured == true;
    return Scaffold(
      appBar: AppBar(title: const Text('Estudo')),
      body: RefreshIndicator(
        onRefresh: () async {
          ref.invalidate(dueCardsProvider(documentId));
          ref.invalidate(quizzesProvider(documentId));
          ref.invalidate(generationsProvider(documentId));
        },
        child: ListView(
          children: [
            if (offline) OfflineBanner(savedAt: due.value?.savedAt ?? quizzes.value!.savedAt!),
            if (!offline && ai != null && !ai.configured) AiUnavailableBanner(reason: ai.reason),
            _Section('Flashcards'),
            due.when(
              loading: () => const LinearProgressIndicator(),
              error: (e, _) => ErrorView(error: e),
              data: (cached) => ListTile(
                leading: const Icon(Icons.style_outlined),
                title: Text(cached.value.dueCount == 0 ? 'Nada para revisar agora' : '${cached.value.dueCount} para revisar agora'),
                subtitle: Text(
                  cached.value.totalCount == 0
                      ? 'Nenhum flashcard ainda.'
                      : '${cached.value.totalCount} no total'
                            '${cached.value.nextDueAt != null && cached.value.dueCount == 0 ? ' · próxima revisão ${formatWhen(cached.value.nextDueAt!)}' : ''}',
                ),
                trailing: cached.value.dueCount > 0 ? const Icon(Icons.chevron_right) : null,
                onTap: cached.value.dueCount > 0 ? () => context.push('/revisar?documento=$documentId') : null,
              ),
            ),
            if (aiReady)
              ListTile(
                leading: const Icon(Icons.auto_awesome),
                title: const Text('Gerar flashcards com a IA'),
                onTap: () => _generate(context, ref, StudyGenerationKind.flashcards),
              ),
            if (!offline)
              ListTile(leading: const Icon(Icons.edit_note), title: const Text('Criar flashcard'), onTap: () => _createCard(context, ref)),
            for (final g in running)
              ListTile(
                leading: const SizedBox.square(dimension: 24, child: CircularProgressIndicator(strokeWidth: 2)),
                title: Text(g.kind == StudyGenerationKind.quiz ? 'Gerando questionário…' : 'Gerando ${g.count} flashcards…'),
                subtitle: const Text('Pode sair da tela: avisamos quando terminar.'),
              ),
            for (final g in failed)
              ListTile(
                leading: Icon(Icons.error_outline, color: Theme.of(context).colorScheme.error),
                title: const Text('A última geração falhou'),
                subtitle: Text(g.failureReason ?? 'Tente de novo.'),
              ),
            _Section('Questionários'),
            if (aiReady)
              ListTile(
                leading: const Icon(Icons.auto_awesome),
                title: const Text('Gerar questionário com a IA'),
                onTap: () => _generate(context, ref, StudyGenerationKind.quiz),
              ),
            quizzes.when(
              loading: () => const LinearProgressIndicator(),
              error: (e, _) => ErrorView(error: e),
              data: (cached) => Column(
                children: [
                  if (cached.value.isEmpty) const ListTile(title: Text('Nenhum questionário ainda.')),
                  for (final q in cached.value)
                    ListTile(
                      leading: const Icon(Icons.quiz_outlined),
                      title: Text(q.title),
                      subtitle: Text(
                        '${q.questionCount} perguntas'
                        '${q.bestCorrect != null ? ' · melhor nota ${q.bestCorrect}/${q.questionCount}' : ''}',
                      ),
                      trailing: const Icon(Icons.chevron_right),
                      enabled: !offline,
                      onTap: () => context.push('/questionarios/${q.id}'),
                    ),
                ],
              ),
            ),
            const SizedBox(height: 32),
          ],
        ),
      ),
    );
  }

  Future<void> _generate(BuildContext context, WidgetRef ref, StudyGenerationKind kind) async {
    final status = await ref.read(aiStatusProvider.future).then<AiStatusResponse?>((s) => s, onError: (_) => null);
    if (!context.mounted) return;
    if (status == null || !status.configured) {
      showMessage(context, status?.reason ?? 'A IA não está disponível agora.');
      return;
    }

    final options = await showModalBottomSheet<(int, String?)>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (_) => _GenerateSheet(kind: kind),
    );
    if (options == null) return;
    try {
      await ref
          .read(apiProvider)
          .study
          .postApiV1DocumentsByDocumentIdStudyGenerations(
            documentId: documentId,
            body: CreateStudyGenerationRequest(kind: kind, count: options.$1, topic: options.$2),
          );
      ref.invalidate(generationsProvider(documentId));
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }

  Future<void> _createCard(BuildContext context, WidgetRef ref) async {
    final front = TextEditingController();
    final back = TextEditingController();
    final ok = await showDialog<bool>(
      context: context,
      builder: (c) => AlertDialog(
        title: const Text('Novo flashcard'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(
              controller: front,
              decoration: const InputDecoration(labelText: 'Frente (pergunta)'),
              maxLines: 3,
              minLines: 1,
            ),
            const SizedBox(height: 12),
            TextField(
              controller: back,
              decoration: const InputDecoration(labelText: 'Verso (resposta)'),
              maxLines: 4,
              minLines: 1,
            ),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Cancelar')),
          FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Salvar')),
        ],
      ),
    );
    if (ok != true || front.text.trim().isEmpty || back.text.trim().isEmpty) return;
    try {
      await ref
          .read(apiProvider)
          .study
          .postApiV1DocumentsByDocumentIdFlashcards(
            documentId: documentId,
            body: FlashcardRequest(front: front.text.trim(), back: back.text.trim()),
          );
      ref.invalidate(dueCardsProvider(documentId));
      if (context.mounted) showMessage(context, 'Flashcard criado.');
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }
}

class _Section extends StatelessWidget {
  const _Section(this.title);

  final String title;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.fromLTRB(16, 20, 16, 4),
    child: Text(title, style: Theme.of(context).textTheme.titleSmall?.copyWith(color: Theme.of(context).colorScheme.primary)),
  );
}

class _GenerateSheet extends StatefulWidget {
  const _GenerateSheet({required this.kind});

  final StudyGenerationKind kind;

  @override
  State<_GenerateSheet> createState() => _GenerateSheetState();
}

class _GenerateSheetState extends State<_GenerateSheet> {
  double _count = 10;
  final _topic = TextEditingController();

  @override
  void dispose() {
    _topic.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final quiz = widget.kind == StudyGenerationKind.quiz;
    return Padding(
      padding: EdgeInsets.fromLTRB(16, 0, 16, 16 + MediaQuery.viewInsetsOf(context).bottom),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(quiz ? 'Gerar questionário' : 'Gerar flashcards', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 12),
          Text(quiz ? '${_count.round()} perguntas' : '${_count.round()} flashcards'),
          Slider(value: _count, min: 3, max: 40, divisions: 37, label: '${_count.round()}', onChanged: (v) => setState(() => _count = v)),
          TextField(
            controller: _topic,
            maxLength: 200,
            decoration: const InputDecoration(labelText: 'Assunto (opcional)', hintText: 'Ex.: capítulo 2'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, (_count.round(), _topic.text.trim().isEmpty ? null : _topic.text.trim())),
            child: const Text('Gerar'),
          ),
        ],
      ),
    );
  }
}
