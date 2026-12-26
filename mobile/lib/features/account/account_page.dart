import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:path_provider/path_provider.dart';
import 'package:share_plus/share_plus.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';
import '../../core/sync/pending_sync.dart';
import '../../core/widgets/common.dart';
import '../auth/auth_controller.dart';

class AccountPage extends ConsumerWidget {
  const AccountPage({super.key});

  /// LGPD: baixa o ZIP com todos os dados da conta (GET /account/export) e abre o "Compartilhar" do aparelho
  /// para a pessoa salvar onde quiser.
  Future<void> _export(BuildContext context, WidgetRef ref) async {
    if (kIsWeb) return;
    showMessage(context, 'Preparando seus dados…');
    try {
      final dir = await getTemporaryDirectory();
      final path = '${dir.path}/meus-dados.zip';
      await ref.read(dioProvider).download('/api/v1/account/export', path, options: Options(receiveTimeout: const Duration(minutes: 5)));
      await SharePlus.instance.share(
        ShareParams(
          files: [XFile(path, mimeType: 'application/zip')],
          title: 'Meus dados',
        ),
      );
      await File(path).delete().catchError((_) => File(path));
    } catch (e) {
      if (context.mounted) showError(context, e);
    }
  }

  Future<void> _delete(BuildContext context, WidgetRef ref) async {
    final password = TextEditingController();
    String? error;
    final deleted = await showDialog<bool>(
      context: context,
      builder: (c) => StatefulBuilder(
        builder: (c, setState) => AlertDialog(
          title: const Text('Excluir conta'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text(
                'Todos os seus documentos, análises, conversas e estudos serão apagados. Não dá para desfazer. '
                'Se quiser uma cópia, use "Baixar meus dados" antes.',
              ),
              const SizedBox(height: 16),
              TextField(
                controller: password,
                obscureText: true,
                decoration: InputDecoration(labelText: 'Digite sua senha para confirmar', errorText: error),
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Cancelar')),
            FilledButton(
              style: FilledButton.styleFrom(backgroundColor: Theme.of(c).colorScheme.error),
              onPressed: () async {
                try {
                  await ref.read(apiProvider).account.deleteApiV1Account(body: DeleteAccountRequest(password: password.text));
                  if (c.mounted) Navigator.pop(c, true);
                } catch (e) {
                  final api = ApiError.from(e);
                  setState(() => error = api.status == 400 ? 'Senha incorreta.' : api.message);
                }
              },
              child: const Text('Excluir definitivamente'),
            ),
          ],
        ),
      ),
    );
    if (deleted == true) {
      await ref.read(authProvider.notifier).logout();
      if (context.mounted) context.go('/entrar?aviso=conta-excluida');
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final auth = ref.watch(authProvider);
    final user = auth is SignedIn ? auth.user : null;
    final pending = ref.watch(pendingSyncProvider).pendingCount;
    return Scaffold(
      appBar: AppBar(title: const Text('Conta')),
      body: ListView(
        children: [
          if (user != null) ListTile(leading: const Icon(Icons.person_outline), title: Text(user.displayName), subtitle: Text(user.email)),
          if (auth is SignedInOffline)
            ListTile(
              leading: const Icon(Icons.cloud_off),
              title: const Text('Sem conexão com o servidor'),
              trailing: TextButton(onPressed: () => ref.read(authProvider.notifier).retry(), child: const Text('Tentar de novo')),
            ),
          if (pending > 0)
            ListTile(
              leading: const Icon(Icons.sync_problem),
              title: Text('$pending alteração(ões) aguardando internet'),
              subtitle: const Text('Progresso de leitura e revisões feitas sem conexão.'),
              trailing: TextButton(onPressed: () => ref.read(pendingSyncProvider).flush(), child: const Text('Enviar agora')),
            ),
          const Divider(),
          const Padding(padding: EdgeInsets.fromLTRB(16, 8, 16, 0), child: Text('Seus dados')),
          if (!kIsWeb)
            ListTile(
              leading: const Icon(Icons.download_outlined),
              title: const Text('Baixar meus dados'),
              subtitle: const Text('Um arquivo ZIP com tudo da sua conta.'),
              onTap: () => _export(context, ref),
            ),
          ListTile(
            leading: const Icon(Icons.privacy_tip_outlined),
            title: const Text('Política de privacidade'),
            onTap: () => launchUrl(Uri.parse('${ref.read(apiUrlProvider)}/privacidade'), mode: LaunchMode.externalApplication),
          ),
          ListTile(
            leading: const Icon(Icons.gavel_outlined),
            title: const Text('Termos de uso'),
            onTap: () => launchUrl(Uri.parse('${ref.read(apiUrlProvider)}/termos'), mode: LaunchMode.externalApplication),
          ),
          ListTile(
            leading: Icon(Icons.delete_forever_outlined, color: Theme.of(context).colorScheme.error),
            title: Text('Excluir conta', style: TextStyle(color: Theme.of(context).colorScheme.error)),
            onTap: () => _delete(context, ref),
          ),
          const Divider(),
          ListTile(
            leading: const Icon(Icons.logout),
            title: const Text('Sair'),
            subtitle: const Text('Apaga do aparelho os PDFs baixados e os dados guardados.'),
            onTap: () => ref.read(authProvider.notifier).logout(),
          ),
        ],
      ),
    );
  }
}
