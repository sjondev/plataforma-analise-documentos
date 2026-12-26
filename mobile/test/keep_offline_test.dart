import 'dart:io';

import 'package:analise_documentos/core/cache/document_files.dart';
import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:path_provider_platform_interface/path_provider_platform_interface.dart';
import 'package:plugin_platform_interface/plugin_platform_interface.dart';

class _TempPaths extends Fake with MockPlatformInterfaceMixin implements PathProviderPlatform {
  _TempPaths(this.dir);

  final String dir;

  @override
  Future<String?> getApplicationSupportPath() async => dir;
}

void main() {
  late Directory temp;

  setUp(() {
    temp = Directory.systemTemp.createTempSync('pdfs');
    PathProviderPlatform.instance = _TempPaths(temp.path);
  });

  tearDown(() => temp.deleteSync(recursive: true));

  test('documento guardado no aparelho não sai quando falta espaço; os outros saem do mais antigo para o mais novo', () async {
    final files = DocumentFiles(Dio(), maxBytes: 250);
    final dir = Directory('${temp.path}/pdfs')..createSync();
    for (final (id, age) in [('fixado', 3), ('antigo', 2), ('novo', 1)]) {
      File('${dir.path}/$id.pdf')
        ..writeAsBytesSync(List.filled(100, 0))
        ..setLastModifiedSync(DateTime.now().subtract(Duration(days: age)));
    }
    await files.pin('fixado');

    // Baixar mais um passa do limite: sai o "antigo" (o fixado é ainda mais antigo, mas fica).
    final dio = Dio()..httpClientAdapter = _PdfAdapter();
    await DocumentFiles(dio, maxBytes: 250).ensure('recente');

    expect(await files.has('fixado'), isTrue);
    expect(await files.has('antigo'), isFalse);
    expect(await files.pinned(), {'fixado'});

    await files.remove('fixado');
    expect(await files.pinned(), isEmpty);
    await files.clear();
    expect(await files.has('novo'), isFalse);
  });
}

class _PdfAdapter implements HttpClientAdapter {
  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<List<int>>? requestStream, Future<void>? cancelFuture) async =>
      ResponseBody.fromBytes(
        List.filled(100, 1),
        200,
        headers: {
          'content-length': ['100'],
        },
      );

  @override
  void close({bool force = false}) {}
}
