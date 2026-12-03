import 'package:analise_documentos/core/providers.dart';
import 'package:analise_documentos/features/library/library_audio.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('botão da biblioteca: pede o áudio do documento inteiro, acompanha e avisa quando fica pronto', () async {
    final requests = <String>[];
    var status = 'none';
    final dio = Dio(BaseOptions(baseUrl: 'http://teste'))
      ..interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) {
            requests.add('${options.method} ${options.path}');
            if (options.method == 'POST') {
              status = 'Generating';
              handler.resolve(Response(requestOptions: options, statusCode: 202, data: <String, Object?>{}));
              return;
            }
            final list = status == 'none'
                ? <Object?>[]
                : [
                    {'documentId': 'doc-1', 'audioId': 'a-1', 'status': status, 'progressPercent': status == 'Ready' ? 100 : 40},
                  ];
            handler.resolve(Response(requestOptions: options, statusCode: 200, data: list));
          },
        ),
      );
    final container = ProviderContainer(overrides: [dioProvider.overrideWithValue(dio)]);
    addTearDown(container.dispose);
    container.listen(libraryAudiosProvider, (_, _) {});

    expect(await container.read(libraryAudiosProvider.future), isEmpty);
    final controller = container.read(libraryAudiosProvider.notifier);
    final ready = <String>[];
    controller.onReady = ready.add;

    await controller.generate('doc-1');
    expect(requests, contains('POST /api/v1/documents/doc-1/audios'));
    final working = container.read(libraryAudiosProvider).value!['doc-1']!;
    expect(working.working, isTrue);
    expect(working.progressPercent, 40);

    status = 'Ready';
    await controller.refresh();
    expect(container.read(libraryAudiosProvider).value!['doc-1']!.status, 'Ready');
    expect(ready, ['doc-1'], reason: 'avisa uma vez quando o áudio pedido fica pronto');
    await controller.refresh();
    expect(ready, ['doc-1']);
  });

  test('áudio que falhou é tentado de novo, sem pedir outro', () async {
    final requests = <String>[];
    final dio = Dio(BaseOptions(baseUrl: 'http://teste'))
      ..interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) {
            requests.add('${options.method} ${options.path}');
            handler.resolve(
              Response(
                requestOptions: options,
                statusCode: 200,
                data: options.method == 'POST'
                    ? <String, Object?>{}
                    : [
                        {'documentId': 'doc-1', 'audioId': 'a-9', 'status': 'Failed', 'progressPercent': 0},
                      ],
              ),
            );
          },
        ),
      );
    final container = ProviderContainer(overrides: [dioProvider.overrideWithValue(dio)]);
    addTearDown(container.dispose);
    await container.read(libraryAudiosProvider.future);
    await container.read(libraryAudiosProvider.notifier).generate('doc-1');
    expect(requests, contains('POST /api/v1/documents/doc-1/audios/a-9/retry'));
    expect(requests.where((r) => r == 'POST /api/v1/documents/doc-1/audios'), isEmpty);
  });
}
