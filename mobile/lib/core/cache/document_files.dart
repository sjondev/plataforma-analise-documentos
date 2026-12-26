import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:path_provider/path_provider.dart';

/// PDFs baixados ficam numa pasta do app (não aparece para outros apps) para abrir sem internet.
/// Guarda no máximo [maxBytes]; os abertos há mais tempo saem primeiro. Tudo é apagado ao sair da conta.
class DocumentFiles {
  DocumentFiles(this._dio, {this.maxBytes = 500 * 1024 * 1024});

  final Dio _dio;
  final int maxBytes;

  Future<Directory> _dir() async {
    final base = await getApplicationSupportDirectory();
    final dir = Directory('${base.path}/pdfs');
    if (!dir.existsSync()) dir.createSync(recursive: true);
    return dir;
  }

  /// Caminho do PDF no aparelho, baixando da API se ainda não tiver.
  Future<String> ensure(String documentId, {void Function(double progress)? onProgress, CancelToken? cancel}) async {
    final dir = await _dir();
    final file = File('${dir.path}/$documentId.pdf');
    if (file.existsSync()) {
      file.setLastModifiedSync(DateTime.now());
      return file.path;
    }

    final partial = File('${file.path}.parte');
    await _dio.download(
      '/api/v1/documents/$documentId/file',
      partial.path,
      cancelToken: cancel,
      onReceiveProgress: (received, total) {
        if (total > 0) onProgress?.call(received / total);
      },
    );
    await partial.rename(file.path);
    await _trim(dir, keep: file.path);
    return file.path;
  }

  /// Só no app web de testes (Flutter web não tem sistema de arquivos): baixa para a memória.
  Future<Uint8List> download(String documentId) async {
    final response = await _dio.get<List<int>>('/api/v1/documents/$documentId/file', options: Options(responseType: ResponseType.bytes));
    return Uint8List.fromList(response.data!);
  }

  Future<bool> has(String documentId) async => !kIsWeb && File('${(await _dir()).path}/$documentId.pdf').existsSync();

  Future<void> remove(String documentId) async {
    if (kIsWeb) return;
    final file = File('${(await _dir()).path}/$documentId.pdf');
    if (file.existsSync()) await file.delete();
  }

  Future<void> clear() async {
    if (kIsWeb) return;
    final dir = await _dir();
    if (dir.existsSync()) await dir.delete(recursive: true);
  }

  Future<void> _trim(Directory dir, {required String keep}) async {
    final files = dir.listSync().whereType<File>().where((f) => f.path.endsWith('.pdf')).toList()
      ..sort((a, b) => a.lastModifiedSync().compareTo(b.lastModifiedSync()));
    var total = files.fold<int>(0, (sum, f) => sum + f.lengthSync());
    for (final file in files) {
      if (total <= maxBytes) break;
      if (file.path == keep) continue;
      total -= file.lengthSync();
      await file.delete();
    }
  }
}
