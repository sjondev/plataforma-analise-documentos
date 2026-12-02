import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/providers.dart';
import '../../core/widgets/common.dart';
import 'study_providers.dart';

final quizProvider = FutureProvider.autoDispose.family<QuizResponse, String>(
  (ref, id) => ref.read(apiProvider).study.getApiV1QuizzesByQuizId(quizId: id),
);

/// Questionário: a API manda as perguntas sem o gabarito; a correção acontece no servidor.
class QuizPage extends ConsumerStatefulWidget {
  const QuizPage({super.key, required this.id});

  final String id;

  @override
  ConsumerState<QuizPage> createState() => _QuizPageState();
}

class _QuizPageState extends ConsumerState<QuizPage> {
  final _answers = <String, int>{};
  QuizAttemptResponse? _result;
  bool _sending = false;

  Future<void> _submit(QuizResponse quiz) async {
    setState(() => _sending = true);
    try {
      final result = await ref
          .read(apiProvider)
          .study
          .postApiV1QuizzesByQuizIdAttempts(
            quizId: quiz.id,
            body: SubmitQuizRequest(answers: [for (final q in quiz.questions) _answers[q.id]!]),
          );
      ref.invalidate(quizzesProvider(quiz.documentId));
      setState(() => _result = result);
    } catch (e) {
      if (mounted) showError(context, e);
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final async = ref.watch(quizProvider(widget.id));
    return Scaffold(
      appBar: AppBar(title: Text(async.value?.title ?? 'Questionário')),
      body: async.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(quizProvider(widget.id))),
        data: (quiz) => _result != null ? _corrections(quiz, _result!) : _questions(quiz),
      ),
    );
  }

  Widget _questions(QuizResponse quiz) {
    final complete = quiz.questions.every((q) => _answers.containsKey(q.id));
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        for (final q in quiz.questions) ...[
          Text('${q.ordinal}. ${q.prompt}', style: Theme.of(context).textTheme.titleMedium),
          RadioGroup<int>(
            groupValue: _answers[q.id],
            onChanged: (v) => setState(() => _answers[q.id] = v!),
            child: Column(
              children: [
                for (var i = 0; i < q.options.length; i++)
                  RadioListTile<int>(value: i, title: Text(q.options[i]), contentPadding: EdgeInsets.zero),
              ],
            ),
          ),
          const SizedBox(height: 12),
        ],
        FilledButton(
          onPressed: complete && !_sending ? () => _submit(quiz) : null,
          child: Text(complete ? 'Corrigir' : 'Responda todas as perguntas'),
        ),
      ],
    );
  }

  Widget _corrections(QuizResponse quiz, QuizAttemptResponse result) {
    final colors = Theme.of(context).colorScheme;
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text('Você acertou ${result.correct} de ${result.total} (${result.percent}%)', style: Theme.of(context).textTheme.titleLarge),
        const SizedBox(height: 16),
        for (final q in result.questions) ...[
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Icon(q.isCorrect ? Icons.check_circle : Icons.cancel, color: q.isCorrect ? Colors.green.shade700 : colors.error),
              const SizedBox(width: 8),
              Expanded(child: Text('${q.ordinal}. ${q.prompt}', style: Theme.of(context).textTheme.titleMedium)),
            ],
          ),
          Padding(
            padding: const EdgeInsets.only(left: 32, top: 4),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                if (!q.isCorrect && q.chosen != null) Text('Sua resposta: ${q.options[q.chosen!]}'),
                Text('Certa: ${q.options[q.correctOption]}', style: const TextStyle(fontWeight: FontWeight.w600)),
                const SizedBox(height: 4),
                Text(q.explanation),
                if (q.page != null)
                  TextButton(
                    onPressed: () => context.push('/documentos/${quiz.documentId}/ler?pagina=${q.page}'),
                    child: Text('Ver p. ${q.page}'),
                  ),
              ],
            ),
          ),
          const Divider(height: 24),
        ],
        FilledButton.tonal(
          onPressed: () => setState(() {
            _result = null;
            _answers.clear();
          }),
          child: const Text('Responder de novo'),
        ),
      ],
    );
  }
}
