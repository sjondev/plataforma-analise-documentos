import 'dart:convert';
import 'dart:typed_data';

import 'package:analise_documentos/core/auth/session.dart';
import 'package:analise_documentos/core/auth/token_store.dart';
import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';

/// API falsa: responde conforme a rota e registra as chamadas.
class FakeApi implements HttpClientAdapter {
  final calls = <String>[];
  int refreshes = 0;
  bool refreshFails = false;
  String validToken = 'access-1';

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    calls.add('${options.method} ${options.path} ${options.headers['Authorization'] ?? ''}'.trim());
    ResponseBody json(int status, Object body) => ResponseBody.fromString(
      jsonEncode(body),
      status,
      headers: {
        'content-type': ['application/json'],
      },
    );
    Map<String, Object?> tokens(String access) => {
      'accessToken': access,
      'accessTokenExpiresAt': DateTime.now().toUtc().add(const Duration(minutes: 15)).toIso8601String(),
      'refreshToken': 'refresh-$access',
      'user': {
        'id': 'u1',
        'email': 'ana@exemplo.com',
        'displayName': 'Ana',
        'roles': ['User'],
      },
    };

    switch (options.path) {
      case '/api/v1/auth/app/login':
        return json(200, tokens('access-1'));
      case '/api/v1/auth/app/refresh':
        refreshes++;
        await Future<void>.delayed(const Duration(milliseconds: 20));
        if (refreshFails) return json(401, {'title': 'Sessão encerrada'});
        validToken = 'access-${refreshes + 1}';
        return json(200, tokens(validToken));
      case '/api/v1/auth/app/logout':
        return ResponseBody.fromString('', 204);
      default:
        return options.headers['Authorization'] == 'Bearer $validToken' ? json(200, {'ok': true}) : json(401, {'title': 'Não autorizado'});
    }
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  late FakeApi api;
  late MemoryTokenStore store;
  late SessionManager session;
  late Dio dio;

  setUp(() {
    api = FakeApi();
    store = MemoryTokenStore();
    session = SessionManager(
      store: store,
      baseUrl: 'http://api',
      authDio: Dio(BaseOptions(baseUrl: 'http://api'))..httpClientAdapter = api,
    );
    dio = Dio(BaseOptions(baseUrl: 'http://api'))..httpClientAdapter = api;
    dio.interceptors.add(AuthInterceptor(session, dio));
  });

  test('login guarda os tokens e as requisições levam o Bearer e o cabeçalho do app', () async {
    final user = await session.login('ana@exemplo.com', 'senha-forte-123');
    expect(user.displayName, 'Ana');
    expect((await store.read())!.refreshToken, 'refresh-access-1');

    final response = await dio.get<Object?>('/api/v1/documents');
    expect(response.statusCode, 200);
    expect(response.requestOptions.headers[appClientHeader], appClientName);
    expect(api.calls.last, 'GET /api/v1/documents Bearer access-1');
  });

  test('access token vencido é renovado antes da requisição, uma vez só para pedidos ao mesmo tempo', () async {
    await session.login('ana@exemplo.com', 'senha-forte-123');
    final tokens = (await store.read())!;
    await store.write(
      AppTokens(
        accessToken: tokens.accessToken,
        accessTokenExpiresAt: DateTime.now().toUtc().subtract(const Duration(minutes: 1)),
        refreshToken: tokens.refreshToken,
      ),
    );

    final results = await Future.wait([for (var i = 0; i < 3; i++) dio.get<Object?>('/api/v1/documents')]);
    expect(results.every((r) => r.statusCode == 200), isTrue);
    expect(api.refreshes, 1, reason: 'cada refresh token vale uma vez: três renovações derrubariam a sessão');
  });

  test('401 da API renova e repete a requisição', () async {
    await session.login('ana@exemplo.com', 'senha-forte-123');
    api.validToken = 'outro'; // o servidor não aceita mais o access token atual
    api.refreshes = 0;
    final response = await dio.get<Object?>('/api/v1/documents');
    expect(response.statusCode, 200);
    expect(api.refreshes, 1);
    expect(api.calls.last, 'GET /api/v1/documents Bearer access-2');
  });

  test('refresh recusado encerra a sessão no aparelho e avisa', () async {
    await session.login('ana@exemplo.com', 'senha-forte-123');
    api.validToken = 'outro';
    api.refreshFails = true;
    final changes = <Object?>[];
    session.changes.listen(changes.add);

    await expectLater(dio.get<Object?>('/api/v1/documents'), throwsA(isA<DioException>()));
    expect(await store.read(), isNull);
    await Future<void>.delayed(Duration.zero);
    expect(changes, [null]);
  });

  test('sair apaga os tokens mesmo sem conexão', () async {
    await session.login('ana@exemplo.com', 'senha-forte-123');
    session = SessionManager(
      store: store,
      baseUrl: 'http://api',
      authDio: Dio(BaseOptions(baseUrl: 'http://127.0.0.1:1', connectTimeout: const Duration(milliseconds: 200))),
    );
    await session.logout();
    expect(await store.read(), isNull);
  });
}
