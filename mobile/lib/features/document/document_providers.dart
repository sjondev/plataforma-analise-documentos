import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/cache/cached.dart';
import '../../core/providers.dart';
import '../../core/realtime/documents_hub.dart';

/// Detalhe do documento, com cache para abrir sem internet. Recarrega com os eventos do SignalR.
final documentProvider = FutureProvider.autoDispose.family<Cached<DocumentResponse>, String>((ref, id) async {
  ref.listen(hubEventsProvider, (_, next) {
    final event = next.value;
    if (event?.documentId != id) return;
    final status = event!.data['status'];
    if (event.name == 'documentInsights' || status == 'Ready' || status == 'Failed') ref.invalidateSelf();
  });
  return fetchCached(
    cache: ref.read(cacheProvider),
    key: 'document:$id',
    fetch: () => ref.read(apiProvider).documents.getApiV1DocumentsById(id: id),
    toJson: (v) => v.toJson(),
    fromJson: (j) => DocumentResponse.fromJson(j! as Map<String, Object?>),
  );
});

/// Situação da IA: se está configurada e o motivo quando não está. Usada para explicar por que o
/// chat, as análises e o estudo estão indisponíveis, em vez de mostrar botões que não funcionam.
final aiStatusProvider = FutureProvider.autoDispose<AiStatusResponse>((ref) => ref.read(apiProvider).ai.getApiV1AiStatus());
