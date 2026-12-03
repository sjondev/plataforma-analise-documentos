import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/format.dart';
import '../../core/providers.dart';
import '../../core/widgets/ai_gate.dart';
import '../../core/widgets/common.dart';
import '../document/document_providers.dart';

final conversationsProvider = FutureProvider.autoDispose.family<List<ConversationSummary>, String>(
  (ref, documentId) => ref.read(apiProvider).conversations.getApiV1Conversations(documentId: documentId),
);

/// Conversas sobre um documento. "Nova conversa" cria uma e abre.
class ConversationsPage extends ConsumerWidget {
  const ConversationsPage({super.key, required this.documentId});

  final String documentId;

  Future<void> _new(BuildContext context, WidgetRef ref) async {
    try {
      final created = await ref
          .read(apiProvider)
          .conversations
          .postApiV1Conversations(body: CreateConversationRequest(documentIds: [documentId]));
      ref.invalidate(conversationsProvider(documentId));
      if (context.mounted) context.push('/conversas/${created.id}');
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final async = ref.watch(conversationsProvider(documentId));
    final aiReady = ref.watch(aiStatusProvider).value?.configured ?? false;
    return Scaffold(
      appBar: AppBar(title: const Text('Perguntar')),
      floatingActionButton: !aiReady
          ? null
          : FloatingActionButton.extended(
              onPressed: () => _new(context, ref),
              icon: const Icon(Icons.add_comment_outlined),
              label: const Text('Nova conversa'),
            ),
      body: AiGate(
        child: async.when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(conversationsProvider(documentId))),
          data: (items) => items.isEmpty
              ? const EmptyView(
                  icon: Icons.forum_outlined,
                  title: 'Nenhuma conversa ainda',
                  message: 'Pergunte qualquer coisa sobre o documento. Cada resposta mostra de que página veio.',
                )
              : ListView.separated(
                  itemCount: items.length,
                  separatorBuilder: (_, _) => const Divider(height: 1),
                  itemBuilder: (context, i) => ListTile(
                    leading: const Icon(Icons.chat_bubble_outline),
                    title: Text(items[i].title),
                    subtitle: Text(formatWhen(items[i].updatedAt)),
                    onTap: () => context.push('/conversas/${items[i].id}'),
                  ),
                ),
        ),
      ),
    );
  }
}
