import 'package:analise_documentos/core/cache/cached.dart';
import 'package:analise_documentos/core/cache/json_cache.dart';
import 'package:analise_documentos/core/errors/api_error.dart';
import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  late JsonCache cache;

  setUp(() async {
    SharedPreferences.setMockInitialValues({});
    cache = JsonCache(await SharedPreferences.getInstance());
  });

  Future<Cached<List<String>>> fetch(Future<List<String>> Function() call) =>
      fetchCached(cache: cache, key: 'lista', fetch: call, toJson: (v) => v, fromJson: (j) => (j! as List).cast<String>());

  DioException offline() => DioException(
    requestOptions: RequestOptions(path: '/x'),
    type: DioExceptionType.connectionError,
  );

  test('sem conexão, devolve a última versão salva e diz de quando é', () async {
    expect((await fetch(() async => ['a', 'b'])).fromCache, isFalse);
    final cached = await fetch(() => Future.error(offline()));
    expect(cached.value, ['a', 'b']);
    expect(cached.fromCache, isTrue);
    expect(cached.savedAt, isNotNull);
  });

  test('sem conexão e sem cache, o erro aparece', () async {
    await expectLater(fetch(() => Future.error(offline())), throwsA(isA<ApiError>().having((e) => e.isOffline, 'offline', isTrue)));
  });

  test('erro da API (ex.: 404) não é escondido pelo cache', () async {
    await fetch(() async => ['a']);
    final notFound = DioException(
      requestOptions: RequestOptions(path: '/x'),
      response: Response(
        requestOptions: RequestOptions(path: '/x'),
        statusCode: 404,
        data: {'title': 'Não encontrado'},
      ),
    );
    await expectLater(fetch(() => Future.error(notFound)), throwsA(isA<ApiError>().having((e) => e.status, 'status', 404)));
  });

  test('sair da conta limpa o cache', () async {
    await fetch(() async => ['a']);
    await cache.clear();
    expect(cache.get('lista'), isNull);
  });
}
