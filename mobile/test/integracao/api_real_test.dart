// Teste do aplicativo contra a API de verdade (docker compose no ar). Não roda no `flutter test` comum:
//   API_URL=http://localhost:3000 MAILPIT_URL=http://localhost:8025 flutter test test/integracao
// Usa o cliente gerado do OpenAPI e a mesma sessão do app (tokens, renovação, cabeçalho X-App-Client).
@Tags(['integracao'])
library;

import 'dart:io';

import 'package:analise_documentos/core/api/generated/api_client.dart';
import 'package:analise_documentos/core/auth/session.dart';
import 'package:analise_documentos/core/auth/token_store.dart';
import 'package:analise_documentos/core/errors/api_error.dart';
import 'package:analise_documentos/features/chat/chat_stream.dart';
import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';

final apiUrl = Platform.environment['API_URL'];
final mailpitUrl = Platform.environment['MAILPIT_URL'] ?? 'http://localhost:8025';

void main() {
  if (apiUrl == null) {
    test('API real', () {}, skip: 'Defina API_URL para rodar contra a API local.');
    return;
  }

  final email = 'app-${DateTime.now().millisecondsSinceEpoch}@exemplo.com';
  const password = 'senha-forte-do-app-123';
  late MemoryTokenStore store;
  late SessionManager session;
  late Dio dio;
  late ApiClient api;

  setUpAll(() async {
    store = MemoryTokenStore();
    session = SessionManager(store: store, baseUrl: apiUrl!);
    dio = Dio(BaseOptions(baseUrl: apiUrl!));
    dio.interceptors.add(AuthInterceptor(session, dio));
    api = ApiClient(dio);

    // Cadastro pelo app (sem CSRF, com X-App-Client) e confirmação pelo link do e-mail (Mailpit).
    await api.auth.postApiV1AuthRegister(
      body: RegisterRequest(email: email, password: password, displayName: 'App Flutter'),
    );
    final mail = Dio(BaseOptions(baseUrl: mailpitUrl));
    Map<String, Object?>? message;
    for (var i = 0; i < 20 && message == null; i++) {
      final list = (await mail.get<Map<String, Object?>>('/api/v1/search', queryParameters: {'query': 'to:$email'})).data!;
      final messages = list['messages']! as List;
      if (messages.isNotEmpty) {
        message = (await mail.get<Map<String, Object?>>('/api/v1/message/${(messages.first as Map)['ID']}')).data;
      } else {
        await Future<void>.delayed(const Duration(milliseconds: 500));
      }
    }

    final link = Uri.parse(RegExp(r'https?://\S+').firstMatch(message!['Text']! as String)!.group(0)!);
    await api.auth.postApiV1AuthConfirmEmail(
      body: ConfirmEmailRequest(userId: link.queryParameters['userId']!, token: link.queryParameters['token']!),
    );
  });

  test('entra, lista, envia um PDF, acompanha o processamento e lê o texto', () async {
    final user = await session.login(email, password);
    expect(user.email, email);
    expect((await api.auth.getApiV1AuthMe()).displayName, 'App Flutter');

    final pdf = File('../eval/documentos/politica-de-ferias.pdf');
    final uploaded = await dio.post<Map<String, Object?>>(
      '/api/v1/documents',
      data: FormData.fromMap({'file': await MultipartFile.fromFile(pdf.path, filename: 'politica-de-ferias.pdf')}),
    );
    final doc = DocumentResponse.fromJson(uploaded.data!);
    expect(doc.status, anyOf('Queued', 'Processing', 'Ready'));

    var current = doc;
    for (var i = 0; i < 120 && current.status != 'Ready' && current.status != 'Failed'; i++) {
      await Future<void>.delayed(const Duration(seconds: 1));
      current = await api.documents.getApiV1DocumentsById(id: doc.id);
    }
    expect(current.status, 'Ready', reason: current.failureReason);

    final list = await api.documents.getApiV1Documents(pageSize: 10);
    expect(list.items.map((d) => d.id), contains(doc.id));

    final pages = await api.documents.getApiV1DocumentsByIdPages(id: doc.id, from: 1, to: 50);
    expect(pages.first.text, isNotEmpty);

    await api.reading.putApiV1DocumentsByDocumentIdProgress(
      documentId: doc.id,
      body: const ProgressRequest(currentPage: 1, listeningSentence: 2),
    );
    final progress = await api.reading.getApiV1DocumentsByDocumentIdProgress(documentId: doc.id);
    expect(progress.listeningSentence, 2);

    final file = await dio.get<List<int>>('/api/v1/documents/${doc.id}/file', options: Options(responseType: ResponseType.bytes));
    expect(String.fromCharCodes(file.data!.take(5)), '%PDF-');

    final status = await api.ai.getApiV1AiStatus();
    final conversation = await api.conversations.postApiV1Conversations(body: CreateConversationRequest(documentIds: [doc.id]));
    if (!status.configured) {
      // Sem chave de IA no servidor: a pergunta é recusada com o código que a tela explica.
      await expectLater(
        ask(dio, conversation.id, 'Quantos dias de férias?').toList(),
        throwsA(isA<ApiError>().having((e) => e.code, 'code', 'ai_not_configured')),
      );
    }

    await api.documents.deleteApiV1DocumentsById(id: doc.id);
  }, timeout: const Timeout(Duration(minutes: 4)));

  test('renova o access token e, ao sair, o token antigo para de valer', () async {
    final before = (await store.read())!;
    final renewed = await session.refresh();
    expect(renewed!.refreshToken, isNot(before.refreshToken));
    expect((await api.auth.getApiV1AuthMe()).email, email);

    await session.logout();
    final old = Dio(BaseOptions(baseUrl: apiUrl!, headers: {'Authorization': 'Bearer ${renewed.accessToken}'}));
    await expectLater(
      old.get<Object?>('/api/v1/auth/me'),
      throwsA(isA<DioException>().having((e) => e.response?.statusCode, 'status', 401)),
    );
  });
}
