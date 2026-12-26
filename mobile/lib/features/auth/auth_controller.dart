import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/providers.dart';
import '../../core/sync/pending_sync.dart';

sealed class AuthState {
  const AuthState();
}

/// Abrindo o app e conferindo os tokens guardados.
class AuthChecking extends AuthState {
  const AuthChecking();
}

class SignedOut extends AuthState {
  const SignedOut();
}

class SignedIn extends AuthState {
  const SignedIn(this.user);
  final CurrentUserResponse user;
}

/// Tem sessão guardada, mas não deu para falar com a API ao abrir (sem internet).
/// O app entra mesmo assim e mostra o que está no cache.
class SignedInOffline extends AuthState {
  const SignedInOffline();
}

final authProvider = NotifierProvider<AuthController, AuthState>(AuthController.new);

class AuthController extends Notifier<AuthState> {
  StreamSubscription<CurrentUserResponse?>? _sub;

  @override
  AuthState build() {
    final session = ref.watch(sessionProvider);
    _sub = session.changes.listen((user) {
      if (user == null) {
        unawaited(_clearDevice());
        state = const SignedOut();
      } else {
        state = SignedIn(user);
      }
    });
    ref.onDispose(() => _sub?.cancel());
    unawaited(_restore());
    return const AuthChecking();
  }

  Future<void> _restore() async {
    final session = ref.read(sessionProvider);
    try {
      final user = await session.restore(() => ref.read(apiProvider).auth.getApiV1AuthMe());
      state = user == null ? const SignedOut() : SignedIn(user);
      if (user != null) unawaited(ref.read(pendingSyncProvider).flush());
    } catch (_) {
      state = await session.store.read() == null ? const SignedOut() : const SignedInOffline();
    }
  }

  Future<void> login(String email, String password) => ref.read(sessionProvider).login(email, password);

  Future<void> logout() async {
    // Tenta enviar o que ficou pendente antes de apagar (sem internet, as pendências se perdem).
    await ref.read(pendingSyncProvider).flush().catchError((_) {});
    await ref.read(sessionProvider).logout();
    await _clearDevice();
  }

  /// Ao sair (ou quando a sessão cai), nada da conta fica no aparelho: cache, PDFs baixados e pendências.
  Future<void> _clearDevice() async {
    await ref.read(cacheProvider).clear();
    await ref.read(documentFilesProvider).clear();
    await ref.read(pendingSyncProvider).clear();
  }

  Future<void> retry() => _restore();
}
