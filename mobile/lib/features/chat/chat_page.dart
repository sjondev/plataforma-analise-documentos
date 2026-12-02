import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:gpt_markdown/gpt_markdown.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';
import '../../core/widgets/common.dart';
import 'chat_stream.dart';

final conversationProvider = FutureProvider.autoDispose.family<ConversationDetail, String>(
  (ref, id) => ref.read(apiProvider).conversations.getApiV1ConversationsById(id: id),
);

/// Conversa: pergunta e resposta em tempo real, com as referências [n] que abrem a página no PDF.
class ChatPage extends ConsumerStatefulWidget {
  const ChatPage({super.key, required this.id});

  final String id;

  @override
  ConsumerState<ChatPage> createState() => _ChatPageState();
}

class _ChatPageState extends ConsumerState<ChatPage> {
  final _input = TextEditingController();
  final _scroll = ScrollController();
  final _extra = <ChatMessageResponse>[];
  CancelToken? _cancel;
  String? _pendingQuestion;
  String _answer = '';
  List<Citation> _sources = const [];
  String? _notice;

  @override
  void dispose() {
    _cancel?.cancel();
    _input.dispose();
    _scroll.dispose();
    super.dispose();
  }

  bool get _busy => _pendingQuestion != null;

  Future<void> _send() async {
    final question = _input.text.trim();
    if (question.isEmpty || _busy) return;
    _input.clear();
    setState(() {
      _pendingQuestion = question;
      _answer = '';
      _sources = const [];
      _notice = null;
    });
    _cancel = CancelToken();
    try {
      await for (final event in ask(ref.read(dioProvider), widget.id, question, cancel: _cancel)) {
        if (!mounted) return;
        switch (event) {
          case ChatSources(:final sources, :final semanticSearchAvailable):
            setState(() {
              _sources = sources;
              if (!semanticSearchAvailable) _notice = 'A busca por significado está fora do ar; usei só a busca por palavras.';
            });
          case ChatDelta(:final text):
            setState(() => _answer += text);
            _toBottom();
          case ChatFailure(:final message):
            setState(() => _notice = message);
          case ChatDone(:final message):
            setState(() {
              _extra
                ..add(ChatMessageResponse(
                  id: 'q-${message.id}',
                  role: ChatRole.user,
                  content: question,
                  citations: const [],
                  usesExternalKnowledge: false,
                  createdAt: message.createdAt,
                ))
                ..add(message);
              _pendingQuestion = null;
              _answer = '';
            });
        }
      }
    } catch (e) {
      if (mounted && !(e is DioException && CancelToken.isCancel(e))) {
        final error = ApiError.from(e);
        setState(() => _notice = error.message);
        _input.text = question;
      }
    } finally {
      if (mounted) setState(() => _pendingQuestion = null);
    }
  }

  void _toBottom() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (_scroll.hasClients) _scroll.jumpTo(_scroll.position.maxScrollExtent);
    });
  }

  void _openCitation(Citation c) => context.push('/documentos/${c.documentId}/ler?pagina=${c.page}');

  @override
  Widget build(BuildContext context) {
    final async = ref.watch(conversationProvider(widget.id));
    return Scaffold(
      appBar: AppBar(title: Text(async.value?.title ?? 'Conversa')),
      body: async.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(conversationProvider(widget.id))),
        data: (conversation) {
          final messages = [...conversation.messages, ..._extra];
          return Column(
            children: [
              Expanded(
                child: messages.isEmpty && !_busy
                    ? const EmptyView(
                        icon: Icons.question_answer_outlined,
                        title: 'Faça uma pergunta',
                        message: 'Exemplos: "Qual é o prazo do contrato?" ou "Resuma a página 15".',
                      )
                    : ListView(
                        controller: _scroll,
                        padding: const EdgeInsets.all(12),
                        children: [
                          for (final m in messages) _Bubble(message: m, onCitation: _openCitation),
                          if (_busy) ...[
                            _Bubble.user(_pendingQuestion!),
                            _Streaming(text: _answer, sources: _sources, onCitation: _openCitation),
                          ],
                        ],
                      ),
              ),
              if (_notice != null)
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
                  child: Text(_notice!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
                ),
              SafeArea(
                top: false,
                child: Padding(
                  padding: const EdgeInsets.fromLTRB(12, 4, 8, 8),
                  child: Row(
                    children: [
                      Expanded(
                        child: TextField(
                          controller: _input,
                          enabled: !_busy,
                          minLines: 1,
                          maxLines: 4,
                          textInputAction: TextInputAction.send,
                          onSubmitted: (_) => _send(),
                          decoration: const InputDecoration(hintText: 'Pergunte sobre o documento', isDense: true),
                        ),
                      ),
                      const SizedBox(width: 8),
                      _busy
                          ? IconButton(tooltip: 'Parar', icon: const Icon(Icons.stop_circle_outlined), onPressed: () => _cancel?.cancel())
                          : IconButton.filled(tooltip: 'Enviar', icon: const Icon(Icons.send), onPressed: _send),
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
}

class _Bubble extends StatelessWidget {
  const _Bubble({required this.message, required this.onCitation});

  factory _Bubble.user(String text) => _Bubble(
        message: ChatMessageResponse(
          id: 'pendente',
          role: ChatRole.user,
          content: text,
          citations: const [],
          usesExternalKnowledge: false,
          createdAt: DateTime.now(),
        ),
        onCitation: (_) {},
      );

  final ChatMessageResponse message;
  final void Function(Citation) onCitation;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    final mine = message.role == ChatRole.user;
    return Align(
      alignment: mine ? Alignment.centerRight : Alignment.centerLeft,
      child: Container(
        margin: const EdgeInsets.symmetric(vertical: 6),
        padding: const EdgeInsets.all(12),
        constraints: const BoxConstraints(maxWidth: 560),
        decoration: BoxDecoration(
          color: mine ? colors.primaryContainer : colors.surfaceContainerHigh,
          borderRadius: BorderRadius.circular(14),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            mine ? Text(message.content) : GptMarkdown(message.content),
            if (!mine && message.grounding?.toJson() == 'NotFound')
              const Padding(padding: EdgeInsets.only(top: 6), child: Text('Não encontrei isso no documento.')),
            if (message.usesExternalKnowledge)
              Padding(
                padding: const EdgeInsets.only(top: 6),
                child: Text('Parte da resposta usa conhecimento de fora do documento.', style: TextStyle(color: colors.onSurfaceVariant)),
              ),
            if (message.citations.isNotEmpty) _Citations(citations: message.citations, onTap: onCitation),
          ],
        ),
      ),
    );
  }
}

class _Streaming extends StatelessWidget {
  const _Streaming({required this.text, required this.sources, required this.onCitation});

  final String text;
  final List<Citation> sources;
  final void Function(Citation) onCitation;

  @override
  Widget build(BuildContext context) => Align(
        alignment: Alignment.centerLeft,
        child: Container(
          margin: const EdgeInsets.symmetric(vertical: 6),
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(color: Theme.of(context).colorScheme.surfaceContainerHigh, borderRadius: BorderRadius.circular(14)),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              text.isEmpty
                  ? Text(sources.isEmpty ? 'Procurando no documento…' : 'Escrevendo a resposta…')
                  : GptMarkdown(text),
              if (sources.isNotEmpty) _Citations(citations: sources, onTap: onCitation),
            ],
          ),
        ),
      );
}

class _Citations extends StatelessWidget {
  const _Citations({required this.citations, required this.onTap});

  final List<Citation> citations;
  final void Function(Citation) onTap;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.only(top: 8),
        child: Wrap(
          spacing: 6,
          runSpacing: 6,
          children: [
            for (final c in citations)
              ActionChip(
                avatar: Text('${c.number}'),
                label: Text(c.pageEnd > c.page ? 'p. ${c.page}–${c.pageEnd}' : 'p. ${c.page}'),
                tooltip: c.excerpt,
                onPressed: () => onTap(c),
              ),
          ],
        ),
      );
}
