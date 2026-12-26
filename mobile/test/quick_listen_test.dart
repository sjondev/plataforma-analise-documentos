import 'dart:async';
import 'dart:convert';

import 'package:analise_documentos/core/api/generated/api_client.dart';
import 'package:analise_documentos/core/providers.dart';
import 'package:analise_documentos/core/sync/pending_sync.dart';
import 'package:analise_documentos/features/library/quick_listen.dart';
import 'package:analise_documentos/features/reader/listening.dart';
import 'package:analise_documentos/features/reader/reader_page.dart';
import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:shared_preferences/shared_preferences.dart';

DocumentResponse _doc(String status, {int? pages = 2}) => DocumentResponse(
  id: 'doc-1',
  title: 'Contrato de aluguel',
  originalFileName: 'contrato.pdf',
  sizeBytes: 1000,
  status: status,
  stage: 'Done',
  pageCount: pages,
  pagesProcessed: pages ?? 0,
  progressPercent: 100,
  pagesWithoutText: 0,
  isFavorite: false,
  tags: const [],
  createdAt: DateTime.utc(2026, 12, 3),
  updatedAt: DateTime.utc(2026, 12, 3),
  pagesFromOcr: 0,
  indexStatus: 'Ready',
  visualStatus: 'Ready',
);

Map<String, Object?> _page(int number, String text) => {
  'number': number,
  'status': 'Done',
  'text': text,
  'wordCount': 6,
  'textSource': 'Pdf',
};

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  test('só mostra o play para documento pronto e com páginas', () {
    expect(canQuickListen(_doc('Ready')), isTrue);
    expect(canQuickListen(_doc('Processing')), isFalse);
    expect(canQuickListen(_doc('Ready', pages: 0)), isFalse);
  });

  test('o play da biblioteca lê sem abrir o documento, de onde a pessoa parou, e para ao fechar', () async {
    final spoken = <String>[];
    final calls = <String>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('flutter_tts'), (
      call,
    ) async {
      calls.add(call.method);
      if (call.method == 'speak') spoken.add(call.arguments as String);
      if (call.method == 'getVoices') return <Object?>[];
      return 1;
    });

    // Parou na 2ª frase da página 1 (progresso guardado no aparelho).
    SharedPreferences.setMockInitialValues({
      'sync:progress': jsonEncode({
        'doc-1': {'page': 1, 'sentence': 1},
      }),
    });
    final prefs = await SharedPreferences.getInstance();
    final dio = Dio(BaseOptions(baseUrl: 'http://teste'))
      ..interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) {
            final data = options.path.endsWith('/pages')
                ? [_page(1, 'Primeira frase do contrato. Segunda frase do contrato.'), _page(2, 'Frase da página dois.')]
                : <String, Object?>{'currentPage': 1, 'listeningSentence': 1, 'updatedAt': '2026-12-03T00:00:00Z'};
            handler.resolve(Response(requestOptions: options, statusCode: 200, data: data));
          },
        ),
      );
    final container = ProviderContainer(
      overrides: [
        preferencesProvider.overrideWithValue(prefs),
        dioProvider.overrideWithValue(dio),
        pendingSyncProvider.overrideWith((ref) => PendingSync(prefs, ref.watch(apiProvider))),
      ],
    );
    addTearDown(container.dispose);

    final doc = _doc('Ready');
    final args = (documentId: doc.id, pageCount: 2, source: null);
    // A barra da biblioteca acompanha a leitura enquanto está na tela.
    container.listen(listeningProvider(args), (_, _) {});
    await container.read(quickListenProvider.notifier).start(doc);
    await pumpEventQueue();

    expect(container.read(quickListenProvider)?.id, 'doc-1');
    expect(spoken, ['Segunda frase do contrato.', 'Frase da página dois.']);
    expect(container.read(listeningProvider(args)).notice, 'Fim do documento.');

    await container.read(quickListenProvider.notifier).close();
    expect(container.read(quickListenProvider), isNull);
    expect(calls.last, 'stop');
  });

  testWidgets('"Voltar ao início" recomeça da primeira frase e a barra cabe num celular estreito', (tester) async {
    final spoken = <String>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('flutter_tts'), (
      call,
    ) async {
      if (call.method == 'speak') spoken.add(call.arguments as String);
      if (call.method == 'getVoices') return <Object?>[];
      return 1;
    });
    SharedPreferences.setMockInitialValues({});
    final prefs = await SharedPreferences.getInstance();
    final dio = Dio(BaseOptions(baseUrl: 'http://teste'))
      ..interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) => handler.resolve(
            Response(
              requestOptions: options,
              statusCode: 200,
              data: options.path.endsWith('/pages')
                  ? [_page(1, 'Primeira frase do contrato. Segunda frase do contrato.'), _page(2, 'Frase da página dois.')]
                  : <String, Object?>{},
            ),
          ),
        ),
      );
    tester.view.physicalSize = const Size(320, 640);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);

    const args = (documentId: 'doc-1', pageCount: 2, source: null);
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          preferencesProvider.overrideWithValue(prefs),
          dioProvider.overrideWithValue(dio),
          pendingSyncProvider.overrideWith((ref) => PendingSync(prefs, ref.watch(apiProvider))),
        ],
        child: MaterialApp(
          home: Scaffold(
            body: const SizedBox.expand(),
            bottomNavigationBar: ListenBar(args: args, currentPage: 2, onFollow: (_) {}),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull); // sem estouro de largura em 320 px

    await tester.tap(find.byTooltip('Voltar ao início'));
    await tester.pumpAndSettle();
    expect(spoken.first, 'Primeira frase do contrato.');
  });

  test('pular ou voltar ao início com a leitura tocando para a frase atual antes (sem correr até o fim)', () async {
    // Imita o Android: a fala só termina quando alguém chama stop; uma fala nova durante outra volta na hora, sem falar.
    final spoken = <String>[];
    Completer<Object?>? current;
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('flutter_tts'), (
      call,
    ) async {
      switch (call.method) {
        case 'getVoices':
          return <Object?>[];
        case 'speak':
          if (current != null) return 0;
          spoken.add(call.arguments as String);
          return (current = Completer<Object?>()).future;
        case 'stop':
          current?.complete(0);
          current = null;
          return 1;
      }
      return 1;
    });
    SharedPreferences.setMockInitialValues({});
    final prefs = await SharedPreferences.getInstance();
    final dio = Dio(BaseOptions(baseUrl: 'http://teste'))
      ..interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) => handler.resolve(
            Response(
              requestOptions: options,
              statusCode: 200,
              data: options.path.endsWith('/pages')
                  ? [_page(1, 'Primeira frase do contrato. Segunda frase do contrato.'), _page(2, 'Frase da página dois.')]
                  : <String, Object?>{},
            ),
          ),
        ),
      );
    final container = ProviderContainer(
      overrides: [
        preferencesProvider.overrideWithValue(prefs),
        dioProvider.overrideWithValue(dio),
        pendingSyncProvider.overrideWith((ref) => PendingSync(prefs, ref.watch(apiProvider))),
      ],
    );
    addTearDown(container.dispose);
    const args = (documentId: 'doc-1', pageCount: 2, source: null);
    container.listen(listeningProvider(args), (_, _) {});
    final controller = container.read(listeningProvider(args).notifier);

    unawaited(controller.play(page: 1, sentence: 0));
    await pumpEventQueue();
    unawaited(controller.skip(1));
    await pumpEventQueue();
    expect(spoken, ['Primeira frase do contrato.', 'Segunda frase do contrato.']);
    expect(container.read(listeningProvider(args)).status, ListeningStatus.playing);

    unawaited(controller.play(page: 1, sentence: 0)); // "Voltar ao início"
    await pumpEventQueue();
    expect(spoken.last, 'Primeira frase do contrato.');
    expect(container.read(listeningProvider(args)).sentence, 0);
    expect(container.read(listeningProvider(args)).notice, isNull);
    await controller.stop();
  });
}
