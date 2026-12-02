import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'api/generated/api_client.dart';
import 'auth/session.dart';
import 'auth/token_store.dart';
import 'cache/document_files.dart';
import 'cache/json_cache.dart';
import 'config/env.dart';

/// Endereço da API. Trocado nos testes.
final apiUrlProvider = Provider<String>((ref) => Env.apiUrl);

final tokenStoreProvider = Provider<TokenStore>((ref) => SecureTokenStore());

/// Preenchido no main() depois de abrir o SharedPreferences.
final preferencesProvider = Provider<SharedPreferences>((ref) => throw UnimplementedError('preferencesProvider'));

final cacheProvider = Provider<JsonCache>((ref) => JsonCache(ref.watch(preferencesProvider)));

final sessionProvider = Provider<SessionManager>((ref) {
  final session = SessionManager(store: ref.watch(tokenStoreProvider), baseUrl: ref.watch(apiUrlProvider));
  ref.onDispose(session.dispose);
  return session;
});

/// Dio com o access token em toda requisição.
final dioProvider = Provider<Dio>((ref) {
  final dio = Dio(
    BaseOptions(
      baseUrl: ref.watch(apiUrlProvider),
      connectTimeout: const Duration(seconds: 15),
      receiveTimeout: const Duration(minutes: 2),
    ),
  );
  dio.interceptors.add(AuthInterceptor(ref.watch(sessionProvider), dio));
  return dio;
});

/// Cliente gerado a partir do OpenAPI (docs/api/openapi-v1.json).
final apiProvider = Provider<ApiClient>((ref) => ApiClient(ref.watch(dioProvider)));

final documentFilesProvider = Provider<DocumentFiles>((ref) => DocumentFiles(ref.watch(dioProvider)));
