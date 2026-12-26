import 'dart:async';

import 'package:dio/dio.dart';

import '../api/generated/api_client.dart';
import '../errors/api_error.dart';
import 'token_store.dart';

/// Cabeçalho que identifica o aplicativo. Sem cookie, a API dispensa o token antiforgery (CSRF).
const appClientHeader = 'X-App-Client';
const appClientName = 'flutter';

/// Sessão do aplicativo: login, renovação do access token e saída.
///
/// O access token dura 15 minutos. Antes de vencer (ou quando a API responde 401), o app troca o
/// refresh token por um par novo em /auth/app/refresh. Só uma renovação roda por vez: pedidos que
/// chegam no meio esperam a mesma.
class SessionManager {
  SessionManager({required this.store, required String baseUrl, Dio? authDio})
    : _authApi = ApiClient(authDio ?? Dio(BaseOptions(baseUrl: baseUrl, headers: {appClientHeader: appClientName})));

  final TokenStore store;
  final ApiClient _authApi;
  final _changes = StreamController<CurrentUserResponse?>.broadcast();
  Future<AppTokens?>? _refreshing;
  CurrentUserResponse? _user;

  /// Avisa quando a pessoa entra ou sai (inclusive quando a sessão cai no servidor).
  Stream<CurrentUserResponse?> get changes => _changes.stream;
  CurrentUserResponse? get user => _user;

  /// Ao abrir o app: se há tokens guardados, confere com a API quem é o usuário.
  Future<CurrentUserResponse?> restore(Future<CurrentUserResponse> Function() fetchMe) async {
    if (await store.read() == null) return null;
    try {
      _setUser(await fetchMe());
    } on DioException catch (e) {
      if (e.response?.statusCode == 401) {
        await _signedOut();
      } else {
        rethrow; // sem internet: a tela mostra o erro e deixa tentar de novo, sem perder a sessão
      }
    }

    return _user;
  }

  Future<CurrentUserResponse> login(String email, String password) async {
    try {
      final response = await _authApi.auth.postApiV1AuthAppLogin(
        body: AppLoginRequest(email: email.trim(), password: password),
      );
      await _save(response);
      _setUser(response.user);
      return response.user;
    } catch (e) {
      throw ApiError.from(e);
    }
  }

  /// Sai da conta: encerra a sessão no servidor e apaga os tokens do aparelho, mesmo sem internet.
  Future<void> logout() async {
    final tokens = await store.read();
    if (tokens != null) {
      try {
        await _authApi.auth.postApiV1AuthAppLogout(body: AppRefreshRequest(refreshToken: tokens.refreshToken));
      } catch (_) {
        // Sem conexão: os tokens somem do aparelho de qualquer forma; a sessão vence sozinha no servidor.
      }
    }

    await _signedOut();
  }

  /// Access token válido para a próxima requisição, renovando se precisar. Nulo se não há sessão.
  Future<String?> accessToken() async {
    final tokens = await store.read();
    if (tokens == null) return null;
    if (!tokens.accessTokenExpired) return tokens.accessToken;
    return (await refresh())?.accessToken;
  }

  /// Troca o refresh token por um par novo. Se a API recusar, a sessão acabou: apaga tudo e avisa.
  Future<AppTokens?> refresh() => _refreshing ??= _doRefresh().whenComplete(() => _refreshing = null);

  Future<AppTokens?> _doRefresh() async {
    final tokens = await store.read();
    if (tokens == null) return null;
    try {
      final response = await _authApi.auth.postApiV1AuthAppRefresh(body: AppRefreshRequest(refreshToken: tokens.refreshToken));
      final saved = await _save(response);
      _setUser(response.user);
      return saved;
    } on DioException catch (e) {
      if (e.response?.statusCode == 401) {
        await _signedOut();
        return null;
      }

      rethrow;
    }
  }

  Future<AppTokens> _save(AppTokenResponse response) async {
    final tokens = AppTokens(
      accessToken: response.accessToken,
      accessTokenExpiresAt: response.accessTokenExpiresAt.toUtc(),
      refreshToken: response.refreshToken,
    );
    await store.write(tokens);
    return tokens;
  }

  Future<void> _signedOut() async {
    await store.clear();
    _setUser(null);
  }

  void _setUser(CurrentUserResponse? user) {
    _user = user;
    _changes.add(user);
  }

  void dispose() => _changes.close();
}

/// Põe o access token em toda requisição e, se a API responder 401, renova uma vez e repete.
class AuthInterceptor extends Interceptor {
  AuthInterceptor(this.session, this.dio);

  final SessionManager session;
  final Dio dio;
  static const _retried = 'auth_retried';

  @override
  Future<void> onRequest(RequestOptions options, RequestInterceptorHandler handler) async {
    options.headers[appClientHeader] = appClientName;
    try {
      final token = await session.accessToken();
      if (token != null) options.headers['Authorization'] = 'Bearer $token';
      handler.next(options);
    } on DioException catch (e) {
      handler.reject(e);
    }
  }

  @override
  Future<void> onError(DioException err, ErrorInterceptorHandler handler) async {
    final request = err.requestOptions;
    if (err.response?.statusCode != 401 || request.extra[_retried] == true) {
      return handler.next(err);
    }

    try {
      final tokens = await session.refresh();
      if (tokens == null) return handler.next(err);
      request.extra[_retried] = true;
      request.headers['Authorization'] = 'Bearer ${tokens.accessToken}';
      handler.resolve(await dio.fetch<dynamic>(request));
    } on DioException catch (e) {
      handler.next(e);
    }
  }
}
