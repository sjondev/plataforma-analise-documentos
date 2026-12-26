import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/providers.dart';
import '../reader/listening.dart';

/// O documento foi guardado no aparelho pela pessoa (PDF e texto de todas as páginas)?
final keptOfflineProvider = FutureProvider.autoDispose.family<bool, String>(
  (ref, documentId) async => (await ref.watch(documentFilesProvider).pinned()).contains(documentId),
);

/// Guarda o documento para ler e ouvir sem internet: baixa o PDF, fixa (não sai quando falta espaço) e baixa o
/// texto de todas as páginas, que o "Ouvir" usa. [onProgress] vai de 0 a 1.
Future<void> keepOffline(WidgetRef ref, DocumentResponse doc, void Function(double progress) onProgress) async {
  final files = ref.read(documentFilesProvider);
  await files.ensure(doc.id, onProgress: (p) => onProgress(p * 0.7));
  await files.pin(doc.id);
  final total = doc.pageCount ?? 0;
  for (var from = 1; from <= total; from += PageTexts.blockSize) {
    await loadPageBlock(ref.read(cacheProvider), ref.read(apiProvider), doc.id, from);
    onProgress(0.7 + 0.3 * (from + PageTexts.blockSize - 1).clamp(0, total) / total);
  }
  onProgress(1);
  ref.invalidate(keptOfflineProvider(doc.id));
}

/// Deixa de guardar: o PDF sai do aparelho (o texto em cache sai junto com o resto ao sair da conta).
Future<void> forgetOffline(WidgetRef ref, String documentId) async {
  await ref.read(documentFilesProvider).remove(documentId);
  ref.invalidate(keptOfflineProvider(documentId));
}
