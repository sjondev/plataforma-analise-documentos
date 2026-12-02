import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/cache/cached.dart';
import '../../core/format.dart';
import '../../core/providers.dart';
import '../../core/realtime/documents_hub.dart';
import '../../core/widgets/common.dart';
import '../document/document_providers.dart';

const analysisModes = <(AnalysisMode, String, String)>[
  (AnalysisMode.quick, 'Rápido', 'Os pontos principais em poucos tópicos'),
  (AnalysisMode.detailed, 'Detalhado', 'Capítulo por capítulo, sem pular partes'),
  (AnalysisMode.executive, 'Executivo', 'Decisões, riscos, números e próximos passos'),
  (AnalysisMode.technical, 'Técnico', 'Métodos, dados, fórmulas e limitações'),
  (AnalysisMode.critical, 'Crítico', 'Pontos fortes, lacunas e contradições'),
  (AnalysisMode.custom, 'Personalizado', 'Você diz o que quer analisar'),
  (AnalysisMode.study, 'Estudo', 'Explicações, exemplos, glossário e revisão'),
];

String modeLabel(AnalysisMode mode) => analysisModes.where((m) => m.$1 == mode).firstOrNull?.$2 ?? mode.toJson();

/// Histórico de análises do documento, guardado no aparelho para ler sem internet.
/// Atualiza sozinho quando o worker termina (evento analysisProgress).
final analysesProvider = FutureProvider.autoDispose.family<Cached<List<AnalysisResponse>>, String>((ref, documentId) {
  ref.listen(hubEventsProvider, (_, next) {
    final event = next.value;
    if (event?.name == 'analysisProgress' && event?.documentId == documentId) {
      final status = event!.data['status'];
      if (status == 'Done' || status == 'Failed') ref.invalidateSelf();
    }
  });
  return fetchCached(
    cache: ref.read(cacheProvider),
    key: 'analyses:$documentId',
    fetch: () => ref.read(apiProvider).insights.getApiV1DocumentsByDocumentIdAnalyses(documentId: documentId),
    toJson: (v) => v.map((a) => a.toJson()).toList(),
    fromJson: (j) => (j! as List).map((a) => AnalysisResponse.fromJson(a as Map<String, Object?>)).toList(),
  );
});

/// Andamento em tempo real da análise que está rodando (percentual e etapa).
final analysisProgressProvider = Provider.autoDispose.family<Map<String, Object?>?, String>((ref, analysisId) {
  final event = ref.watch(hubEventsProvider).value;
  return event?.name == 'analysisProgress' && event?.data['analysisId'] == analysisId ? event!.data : null;
});

class AnalysesPage extends ConsumerWidget {
  const AnalysesPage({super.key, required this.documentId});

  final String documentId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final async = ref.watch(analysesProvider(documentId));
    final offline = async.value?.fromCache ?? false;
    final ai = ref.watch(aiStatusProvider).value;
    return Scaffold(
      appBar: AppBar(title: const Text('Análises')),
      floatingActionButton: offline || ai?.configured != true
          ? null
          : FloatingActionButton.extended(
              onPressed: () => _request(context, ref),
              icon: const Icon(Icons.auto_awesome),
              label: const Text('Nova análise'),
            ),
      body: async.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(analysesProvider(documentId))),
        data: (cached) => Column(
          children: [
            if (cached.fromCache) OfflineBanner(savedAt: cached.savedAt!),
            if (!cached.fromCache && ai != null && !ai.configured) AiUnavailableBanner(reason: ai.reason),
            Expanded(
              child: cached.value.isEmpty
                  ? EmptyView(
                      icon: Icons.insights_outlined,
                      title: 'Nenhuma análise ainda',
                      message: ai?.configured == true ? 'Escolha um modo em "Nova análise".' : null,
                    )
                  : RefreshIndicator(
                      onRefresh: () => ref.refresh(analysesProvider(documentId).future),
                      child: ListView.separated(
                        itemCount: cached.value.length,
                        separatorBuilder: (_, _) => const Divider(height: 1),
                        itemBuilder: (context, i) => _AnalysisTile(analysis: cached.value[i]),
                      ),
                    ),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _request(BuildContext context, WidgetRef ref) async {
    final AiStatusResponse status;
    try {
      status = await ref.read(aiStatusProvider.future);
    } catch (e) {
      if (context.mounted) showError(context, e);
      return;
    }

    if (!context.mounted) return;
    if (!status.configured) {
      showMessage(context, status.reason ?? 'A IA não está configurada no servidor.');
      return;
    }

    final choice = await showModalBottomSheet<(AnalysisMode, String?)>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (_) => const _ModePicker(),
    );
    if (choice == null) return;
    try {
      await ref
          .read(apiProvider)
          .insights
          .postApiV1DocumentsByDocumentIdAnalyses(
            documentId: documentId,
            body: CreateAnalysisRequest(mode: choice.$1, instruction: choice.$2),
          );
      ref.invalidate(analysesProvider(documentId));
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }
}

class _AnalysisTile extends ConsumerWidget {
  const _AnalysisTile({required this.analysis});

  final AnalysisResponse analysis;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final status = analysis.status.toJson();
    final progress = ref.watch(analysisProgressProvider(analysis.id));
    final running = status == 'Queued' || status == 'Running';
    final subtitle = switch (status) {
      'Done' => '${formatWhen(analysis.createdAt)}${analysis.fromCache ? ' · reaproveitada' : ''}',
      'Failed' => 'Falhou: ${analysis.failureReason ?? 'tente de novo'}',
      _ => progress?['step'] as String? ?? (status == 'Queued' ? 'Na fila…' : 'Analisando…'),
    };
    return ListTile(
      leading: running
          ? SizedBox.square(
              dimension: 24,
              child: CircularProgressIndicator(
                strokeWidth: 2,
                value: (progress?['percent'] as int? ?? 0) > 0 ? (progress!['percent']! as int) / 100 : null,
              ),
            )
          : Icon(status == 'Failed' ? Icons.error_outline : Icons.article_outlined),
      title: Text(modeLabel(analysis.mode) + (analysis.instruction != null ? ': ${analysis.instruction}' : '')),
      subtitle: Text(subtitle),
      enabled: status == 'Done',
      onTap: status == 'Done' ? () => context.push('/documentos/${analysis.documentId}/analises/${analysis.id}') : null,
    );
  }
}

class _ModePicker extends StatefulWidget {
  const _ModePicker();

  @override
  State<_ModePicker> createState() => _ModePickerState();
}

class _ModePickerState extends State<_ModePicker> {
  AnalysisMode _mode = AnalysisMode.quick;
  final _instruction = TextEditingController();

  @override
  void dispose() {
    _instruction.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final needsText = _mode == AnalysisMode.custom;
    final allowsText = needsText || _mode == AnalysisMode.study;
    return Padding(
      padding: EdgeInsets.fromLTRB(16, 0, 16, 16 + MediaQuery.viewInsetsOf(context).bottom),
      child: SingleChildScrollView(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Modo de análise', style: Theme.of(context).textTheme.titleMedium),
            RadioGroup<AnalysisMode>(
              groupValue: _mode,
              onChanged: (v) => setState(() => _mode = v!),
              child: Column(
                children: [
                  for (final (mode, label, description) in analysisModes)
                    RadioListTile<AnalysisMode>(
                      value: mode,
                      title: Text(label),
                      subtitle: Text(description),
                      contentPadding: EdgeInsets.zero,
                    ),
                ],
              ),
            ),
            if (allowsText)
              TextField(
                controller: _instruction,
                maxLength: 500,
                decoration: InputDecoration(
                  labelText: needsText ? 'O que você quer analisar?' : 'Assunto (opcional)',
                  hintText: needsText ? 'Ex.: riscos para o contratante' : 'Ex.: só o capítulo 3',
                ),
              ),
            const SizedBox(height: 8),
            FilledButton(
              onPressed: needsText && _instruction.text.trim().isEmpty
                  ? null
                  : () => Navigator.pop(context, (
                      _mode,
                      allowsText && _instruction.text.trim().isNotEmpty ? _instruction.text.trim() : null,
                    )),
              child: const Text('Gerar análise'),
            ),
          ],
        ),
      ),
    );
  }
}

/// Uma análise em Markdown. As páginas [p. N] viram links que abrem o PDF naquela página.
class AnalysisPage extends ConsumerWidget {
  const AnalysisPage({super.key, required this.documentId, required this.analysisId});

  final String documentId;
  final String analysisId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final analysis = ref.watch(analysesProvider(documentId)).value?.value.where((a) => a.id == analysisId).firstOrNull;
    final result = analysis?.result ?? '';
    final answerKey = analysis?.mode.toJson() == 'Study' ? splitAnswerKey(result) : (body: result, answerKey: null);
    return Scaffold(
      appBar: AppBar(title: Text(analysis == null ? 'Análise' : modeLabel(analysis.mode))),
      body: analysis == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: [
                _Markdown(text: answerKey.body, documentId: documentId),
                if (answerKey.answerKey != null) _AnswerKey(text: answerKey.answerKey!, documentId: documentId),
                const SizedBox(height: 16),
                Text(
                  'Gerada ${formatWhen(analysis.createdAt)} · ${analysis.model ?? ''} · prompt ${analysis.promptVersion ?? ''}',
                  style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant, fontSize: 12),
                ),
              ],
            ),
    );
  }
}

class _Markdown extends StatelessWidget {
  const _Markdown({required this.text, required this.documentId});

  final String text;
  final String documentId;

  @override
  Widget build(BuildContext context) => GptMarkdown(
    linkPages(text),
    onLinkTap: (url, _) {
      final page = int.tryParse(url.replaceFirst('pagina:', ''));
      if (page != null) context.push('/documentos/$documentId/ler?pagina=$page');
    },
  );
}

/// Gabarito do material de estudo, escondido até a pessoa pedir (para tentar responder antes).
class _AnswerKey extends StatefulWidget {
  const _AnswerKey({required this.text, required this.documentId});

  final String text;
  final String documentId;

  @override
  State<_AnswerKey> createState() => _AnswerKeyState();
}

class _AnswerKeyState extends State<_AnswerKey> {
  bool _open = false;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      const SizedBox(height: 12),
      OutlinedButton(onPressed: () => setState(() => _open = !_open), child: Text(_open ? 'Esconder gabarito' : 'Mostrar gabarito')),
      if (_open) ...[
        const SizedBox(height: 12),
        Text('Gabarito', style: Theme.of(context).textTheme.titleLarge),
        _Markdown(text: widget.text, documentId: widget.documentId),
      ],
    ],
  );
}

/// O material de estudo (analysis@3) termina com "## Gabarito". Material antigo não tem: devolve o texto inteiro.
({String body, String? answerKey}) splitAnswerKey(String text) {
  final match = RegExp(r'^##\s+Gabarito\s*$', multiLine: true, caseSensitive: false).firstMatch(text);
  if (match == null) return (body: text, answerKey: null);
  final after = text.substring(match.end);
  final next = RegExp(r'^##\s+\S', multiLine: true).firstMatch(after);
  final key = (next == null ? after : after.substring(0, next.start)).trim();
  final body = (text.substring(0, match.start) + (next == null ? '' : after.substring(next.start))).trim();
  return (body: body, answerKey: key.isEmpty ? null : key);
}

/// "[p. 12]" e "[p. 12–14]" viram links internos "pagina:12".
String linkPages(String markdown) => markdown.replaceAllMapped(
  RegExp(r'\[p\. (\d+)(?:[–-](\d+))?\]'),
  (m) => '[p. ${m[1]}${m[2] != null ? '–${m[2]}' : ''}](pagina:${m[1]})',
);
