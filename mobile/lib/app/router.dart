import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../features/confidential/confidential_page.dart';
import '../features/account/account_page.dart';
import '../features/analyses/analyses_page.dart';
import '../features/auth/auth_controller.dart';
import '../features/auth/forgot_password_page.dart';
import '../features/auth/login_page.dart';
import '../features/auth/register_page.dart';
import '../features/chat/chat_page.dart';
import '../features/chat/conversations_page.dart';
import '../features/document/document_page.dart';
import '../features/library/library_page.dart';
import '../features/reader/reader_page.dart';
import '../features/study/quiz_page.dart';
import '../features/study/review_page.dart';
import '../features/study/study_page.dart';

const _publicPaths = {'/entrar', '/cadastro', '/esqueci-senha'};

const _notices = {
  'conta-criada': 'Conta criada. Confirme seu e-mail pelo link que enviamos e depois entre.',
  'conta-excluida': 'Sua conta e todos os seus dados foram excluídos.',
};

final routerProvider = Provider<GoRouter>((ref) {
  final authChanges = ValueNotifier<AuthState>(ref.read(authProvider));
  ref.listen(authProvider, (_, next) => authChanges.value = next);
  ref.onDispose(authChanges.dispose);

  return GoRouter(
    initialLocation: '/',
    refreshListenable: authChanges,
    redirect: (context, state) {
      final auth = authChanges.value;
      final path = state.uri.path;
      if (auth is AuthChecking) return path == '/carregando' ? null : '/carregando';
      final signedIn = auth is SignedIn || auth is SignedInOffline;
      if (!signedIn) return _publicPaths.contains(path) ? null : '/entrar';
      if (_publicPaths.contains(path) || path == '/carregando') return '/';
      return null;
    },
    routes: [
      GoRoute(
        path: '/carregando',
        builder: (_, _) => const Scaffold(body: Center(child: CircularProgressIndicator())),
      ),
      GoRoute(
        path: '/entrar',
        builder: (_, state) => LoginPage(notice: _notices[state.uri.queryParameters['aviso']]),
      ),
      GoRoute(path: '/cadastro', builder: (_, _) => const RegisterPage()),
      GoRoute(path: '/esqueci-senha', builder: (_, _) => const ForgotPasswordPage()),
      StatefulShellRoute.indexedStack(
        builder: (context, state, shell) => _HomeShell(shell: shell),
        branches: [
          StatefulShellBranch(
            routes: [GoRoute(path: '/', builder: (_, _) => const LibraryPage())],
          ),
          StatefulShellBranch(
            routes: [GoRoute(path: '/revisoes', builder: (_, _) => const ReviewPage())],
          ),
          StatefulShellBranch(
            routes: [GoRoute(path: '/conta', builder: (_, _) => const AccountPage())],
          ),
        ],
      ),
      GoRoute(path: '/sigiloso', builder: (_, _) => const ConfidentialPage()),
      GoRoute(
        path: '/revisar',
        builder: (_, state) => ReviewPage(documentId: state.uri.queryParameters['documento']),
      ),
      GoRoute(
        path: '/documentos/:id',
        builder: (_, state) => DocumentPage(id: state.pathParameters['id']!),
        routes: [
          GoRoute(
            path: 'ler',
            builder: (_, state) =>
                ReaderPage(id: state.pathParameters['id']!, page: int.tryParse(state.uri.queryParameters['pagina'] ?? '')),
          ),
          GoRoute(
            path: 'perguntar',
            builder: (_, state) => ConversationsPage(documentId: state.pathParameters['id']!),
          ),
          GoRoute(
            path: 'analises',
            builder: (_, state) => AnalysesPage(documentId: state.pathParameters['id']!),
            routes: [
              GoRoute(
                path: ':analysisId',
                builder: (_, state) =>
                    AnalysisPage(documentId: state.pathParameters['id']!, analysisId: state.pathParameters['analysisId']!),
              ),
            ],
          ),
          GoRoute(
            path: 'estudo',
            builder: (_, state) => StudyPage(documentId: state.pathParameters['id']!),
          ),
        ],
      ),
      GoRoute(
        path: '/conversas/:id',
        builder: (_, state) => ChatPage(id: state.pathParameters['id']!),
      ),
      GoRoute(
        path: '/questionarios/:id',
        builder: (_, state) => QuizPage(id: state.pathParameters['id']!),
      ),
    ],
  );
});

class _HomeShell extends StatelessWidget {
  const _HomeShell({required this.shell});

  final StatefulNavigationShell shell;

  @override
  Widget build(BuildContext context) => Scaffold(
    body: shell,
    bottomNavigationBar: NavigationBar(
      selectedIndex: shell.currentIndex,
      onDestinationSelected: (i) => shell.goBranch(i, initialLocation: i == shell.currentIndex),
      destinations: const [
        NavigationDestination(icon: Icon(Icons.folder_outlined), selectedIcon: Icon(Icons.folder), label: 'Biblioteca'),
        NavigationDestination(icon: Icon(Icons.style_outlined), selectedIcon: Icon(Icons.style), label: 'Revisar'),
        NavigationDestination(icon: Icon(Icons.person_outline), selectedIcon: Icon(Icons.person), label: 'Conta'),
      ],
    ),
  );
}
