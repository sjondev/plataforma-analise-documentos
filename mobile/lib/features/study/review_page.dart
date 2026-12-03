import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/format.dart';
import '../../core/providers.dart';
import '../../core/sync/pending_sync.dart';
import '../../core/widgets/common.dart';
import 'study_providers.dart';

const _grades = <(ReviewGrade, String, String)>[
  (ReviewGrade.again, 'Errei', 'volta em 10 minutos'),
  (ReviewGrade.hard, 'Difícil', 'intervalo curto'),
  (ReviewGrade.good, 'Bom', 'intervalo normal'),
  (ReviewGrade.easy, 'Fácil', 'intervalo maior'),
];

/// Revisão de flashcards (repetição espaçada). Sem internet, as respostas ficam guardadas e são
/// enviadas quando a conexão voltar; o servidor calcula a próxima data na hora do envio.
class ReviewPage extends ConsumerStatefulWidget {
  const ReviewPage({super.key, this.documentId});

  final String? documentId;

  @override
  ConsumerState<ReviewPage> createState() => _ReviewPageState();
}

class _ReviewPageState extends ConsumerState<ReviewPage> {
  int _index = 0;
  bool _showBack = false;
  bool _sending = false;
  int _queued = 0;
  final _done = <ReviewGrade, int>{};

  Future<void> _answer(FlashcardDueItem item, ReviewGrade grade) async {
    setState(() => _sending = true);
    try {
      await ref
          .read(apiProvider)
          .study
          .postApiV1FlashcardsByIdReview(
            id: item.card.id,
            body: ReviewRequest(grade: grade),
          );
    } catch (e) {
      final error = ApiError.from(e);
      if (!error.isOffline) {
        if (mounted) {
          showError(context, e);
          setState(() => _sending = false);
        }
        return;
      }

      await ref.read(pendingSyncProvider).queueReview(item.card.id, grade);
      _queued++;
    }

    if (!mounted) return;
    setState(() {
      _done[grade] = (_done[grade] ?? 0) + 1;
      _index++;
      _showBack = false;
      _sending = false;
    });
  }

  @override
  Widget build(BuildContext context) {
    final async = ref.watch(dueCardsProvider(widget.documentId));
    return Scaffold(
      appBar: AppBar(title: const Text('Revisar flashcards')),
      body: async.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(dueCardsProvider(widget.documentId))),
        data: (cached) {
          final cards = cached.value.cards;
          if (cards.isEmpty) {
            return EmptyView(
              icon: Icons.check_circle_outline,
              title: 'Nada para revisar agora',
              message: cached.value.nextDueAt != null ? 'Próxima revisão ${formatWhen(cached.value.nextDueAt!)}.' : null,
            );
          }

          if (_index >= cards.length) return _summary(context);
          final item = cards[_index];
          return Column(
            children: [
              if (cached.fromCache) OfflineBanner(savedAt: cached.savedAt!),
              LinearProgressIndicator(value: _index / cards.length),
              Padding(
                padding: const EdgeInsets.all(12),
                child: Text(
                  '${_index + 1} de ${cards.length} · ${item.documentTitle}',
                  style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant),
                ),
              ),
              Expanded(
                child: GestureDetector(
                  onTap: () => setState(() => _showBack = true),
                  child: Card(
                    margin: const EdgeInsets.symmetric(horizontal: 16),
                    child: Padding(
                      padding: const EdgeInsets.all(24),
                      child: Center(
                        child: SingleChildScrollView(
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Text(item.card.front, style: Theme.of(context).textTheme.titleLarge, textAlign: TextAlign.center),
                              if (_showBack) ...[
                                const Divider(height: 32),
                                Text(item.card.back, style: Theme.of(context).textTheme.bodyLarge, textAlign: TextAlign.center),
                                if (item.card.page != null)
                                  TextButton(
                                    onPressed: () => context.push('/documentos/${item.card.documentId}/ler?pagina=${item.card.page}'),
                                    child: Text('Ver p. ${item.card.page}'),
                                  ),
                              ],
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
              SafeArea(
                top: false,
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: !_showBack
                      ? SizedBox(
                          width: double.infinity,
                          child: FilledButton(onPressed: () => setState(() => _showBack = true), child: const Text('Mostrar resposta')),
                        )
                      : Row(
                          children: [
                            for (final (grade, label, hint) in _grades)
                              Expanded(
                                child: Padding(
                                  padding: const EdgeInsets.symmetric(horizontal: 3),
                                  child: Tooltip(
                                    message: hint,
                                    child: (grade == ReviewGrade.easy ? FilledButton.new : FilledButton.tonal)(
                                      onPressed: _sending ? null : () => _answer(item, grade),
                                      child: Text(label),
                                    ),
                                  ),
                                ),
                              ),
                          ],
                        ),
                ),
              ),
            ],
          );
        },
      ),
    );
  }

  Widget _summary(BuildContext context) {
    final total = _done.values.fold(0, (a, b) => a + b);
    return EmptyView(
      icon: Icons.celebration_outlined,
      title: 'Revisão concluída: $total flashcard(s)',
      message:
          '${_done[ReviewGrade.again] ?? 0} para rever em breve.'
          '${_queued > 0 ? '\n$_queued resposta(s) sem internet serão enviadas quando a conexão voltar.' : ''}',
      action: FilledButton.tonal(onPressed: () => context.pop(), child: const Text('Voltar')),
    );
  }
}
