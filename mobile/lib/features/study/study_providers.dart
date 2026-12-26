import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/cache/cached.dart';
import '../../core/providers.dart';
import '../../core/realtime/documents_hub.dart';

/// Flashcards para revisar agora (de um documento ou de todos), guardados no aparelho para revisar
/// sem internet. As respostas feitas offline entram na fila de sincronização.
final dueCardsProvider = FutureProvider.autoDispose.family<Cached<DueFlashcardsResponse>, String?>((ref, documentId) {
  return fetchCached(
    cache: ref.read(cacheProvider),
    key: 'due:${documentId ?? 'todos'}',
    fetch: () => ref.read(apiProvider).study.getApiV1FlashcardsDue(documentId: documentId, limit: 100),
    toJson: (v) => v.toJson(),
    fromJson: (j) => DueFlashcardsResponse.fromJson(j! as Map<String, Object?>),
  );
});

/// Gerações de flashcards e questionários do documento. Recarrega com o evento studyProgress.
final generationsProvider = FutureProvider.autoDispose.family<List<StudyGenerationResponse>, String>((ref, documentId) {
  ref.listen(hubEventsProvider, (_, next) {
    final event = next.value;
    if (event?.name == 'studyProgress' && event?.documentId == documentId) {
      final status = event!.data['status'];
      if (status == 'Done' || status == 'Failed') {
        ref.invalidateSelf();
        ref.invalidate(quizzesProvider(documentId));
        ref.invalidate(dueCardsProvider(documentId));
        ref.invalidate(flashcardsProvider(documentId));
      }
    }
  });
  return ref.read(apiProvider).study.getApiV1DocumentsByDocumentIdStudyGenerations(documentId: documentId);
});

final quizzesProvider = FutureProvider.autoDispose.family<Cached<List<QuizSummaryResponse>>, String>((ref, documentId) {
  return fetchCached(
    cache: ref.read(cacheProvider),
    key: 'quizzes:$documentId',
    fetch: () => ref.read(apiProvider).study.getApiV1DocumentsByDocumentIdQuizzes(documentId: documentId),
    toJson: (v) => v.map((q) => q.toJson()).toList(),
    fromJson: (j) => (j! as List).map((q) => QuizSummaryResponse.fromJson(q as Map<String, Object?>)).toList(),
  );
});

final flashcardsProvider = FutureProvider.autoDispose.family<List<FlashcardResponse>, String>(
  (ref, documentId) => ref.read(apiProvider).study.getApiV1DocumentsByDocumentIdFlashcards(documentId: documentId),
);
