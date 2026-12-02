import 'package:dio/dio.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';
import '../../core/widgets/common.dart';
import 'library_controller.dart';

const maxUploadBytes = 100 * 1024 * 1024;

/// Escolhe um PDF no aparelho e envia para a API (POST /documents), mostrando o progresso.
/// O antivírus e a validação rodam na API; se o arquivo já existir na biblioteca, pergunta se quer enviar mesmo assim.
Future<void> pickAndUpload(BuildContext context, WidgetRef ref) async {
  final files = await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['pdf']);
  final file = files.firstOrNull;
  if (file == null || !context.mounted) return;

  final length = await file.length() ?? 0;
  if (length > maxUploadBytes) {
    if (context.mounted) showMessage(context, 'O arquivo tem mais de 100 MB, o limite por PDF.');
    return;
  }

  if (!context.mounted) return;
  final progress = ValueNotifier<double>(0);
  final cancel = CancelToken();
  showDialog<void>(
    context: context,
    barrierDismissible: false,
    builder: (dialogContext) => AlertDialog(
      title: Text('Enviando ${file.name}'),
      content: ValueListenableBuilder(
        valueListenable: progress,
        builder: (_, value, _) => Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            LinearProgressIndicator(value: value == 0 ? null : value),
            const SizedBox(height: 8),
            Text(value >= 1 ? 'Conferindo o arquivo (antivírus)…' : '${(value * 100).round()}%'),
          ],
        ),
      ),
      actions: [TextButton(onPressed: () => cancel.cancel(), child: const Text('Cancelar'))],
    ),
  );

  Future<DocumentResponse> send({bool allowDuplicate = false}) async {
    final form = FormData.fromMap({
      'file': MultipartFile.fromStream(
        () => file.readAsByteStream(),
        length,
        filename: file.name,
        contentType: DioMediaType('application', 'pdf'),
      ),
    });
    final response = await ref
        .read(dioProvider)
        .post<Map<String, Object?>>(
          '/api/v1/documents',
          data: form,
          queryParameters: allowDuplicate ? {'allowDuplicate': true} : null,
          cancelToken: cancel,
          onSendProgress: (sent, total) => progress.value = total <= 0 ? 0 : sent / total,
        );
    return DocumentResponse.fromJson(response.data!);
  }

  void closeDialog() {
    if (context.mounted) Navigator.of(context, rootNavigator: true).pop();
  }

  try {
    DocumentResponse doc;
    try {
      doc = await send();
    } on DioException catch (e) {
      final error = ApiError.from(e);
      if (error.code != 'duplicate') rethrow;
      closeDialog();
      if (!context.mounted) return;
      final again = await showDialog<bool>(
        context: context,
        builder: (c) => AlertDialog(
          title: const Text('Arquivo repetido'),
          content: Text(error.message),
          actions: [
            TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Não enviar')),
            FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Enviar mesmo assim')),
          ],
        ),
      );
      if (again != true || !context.mounted) return;
      progress.value = 0;
      showDialog<void>(
        context: context,
        barrierDismissible: false,
        builder: (_) => const AlertDialog(content: LinearProgressIndicator()),
      );
      doc = await send(allowDuplicate: true);
    }

    closeDialog();
    ref.read(libraryProvider.notifier).upsert(doc);
    if (context.mounted) showMessage(context, 'Enviado. O processamento continua mesmo se você fechar o app.');
  } on DioException catch (e) {
    closeDialog();
    if (context.mounted && !CancelToken.isCancel(e)) showError(context, e);
  } finally {
    progress.dispose();
  }
}
