import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';

/// Cadastro. Como no app web, não entra direto: a pessoa confirma o e-mail pelo link e depois entra.
class RegisterPage extends ConsumerStatefulWidget {
  const RegisterPage({super.key});

  @override
  ConsumerState<RegisterPage> createState() => _RegisterPageState();
}

class _RegisterPageState extends ConsumerState<RegisterPage> {
  final _form = GlobalKey<FormState>();
  final _name = TextEditingController();
  final _email = TextEditingController();
  final _password = TextEditingController();
  bool _accepted = false;
  bool _busy = false;
  ApiError? _error;

  @override
  void dispose() {
    _name.dispose();
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_form.currentState!.validate()) return;
    if (!_accepted) {
      setState(() => _error = const ApiError('Para criar a conta, aceite os termos de uso e a política de privacidade.'));
      return;
    }

    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(apiProvider)
          .auth
          .postApiV1AuthRegister(
            body: RegisterRequest(email: _email.text.trim(), password: _password.text, displayName: _name.text.trim()),
          );
      if (mounted) context.go('/entrar?aviso=conta-criada');
    } catch (e) {
      setState(() => _error = ApiError.from(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  void _open(String path) => launchUrl(Uri.parse('${ref.read(apiUrlProvider)}$path'), mode: LaunchMode.externalApplication);

  @override
  Widget build(BuildContext context) {
    final fieldErrors = _error?.fieldErrors ?? const {};
    return Scaffold(
      appBar: AppBar(title: const Text('Criar conta')),
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(24),
          child: Form(
            key: _form,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                TextFormField(
                  controller: _name,
                  decoration: InputDecoration(labelText: 'Nome', errorText: fieldErrors['displayname']?.first),
                  textCapitalization: TextCapitalization.words,
                  validator: (v) => (v ?? '').trim().isEmpty ? 'Informe seu nome.' : null,
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _email,
                  decoration: InputDecoration(labelText: 'E-mail', errorText: fieldErrors['email']?.first),
                  keyboardType: TextInputType.emailAddress,
                  validator: (v) => (v ?? '').trim().contains('@') ? null : 'Informe um e-mail válido.',
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _password,
                  decoration: InputDecoration(
                    labelText: 'Senha',
                    helperText: 'Pelo menos 10 caracteres.',
                    errorText: fieldErrors['password']?.first,
                  ),
                  obscureText: true,
                  validator: (v) => (v ?? '').length < 10 ? 'A senha precisa ter pelo menos 10 caracteres.' : null,
                ),
                const SizedBox(height: 12),
                CheckboxListTile(
                  value: _accepted,
                  onChanged: (v) => setState(() => _accepted = v ?? false),
                  contentPadding: EdgeInsets.zero,
                  controlAffinity: ListTileControlAffinity.leading,
                  title: const Text('Li e aceito os termos de uso e a política de privacidade.'),
                ),
                Wrap(
                  spacing: 8,
                  children: [
                    TextButton(onPressed: () => _open('/termos'), child: const Text('Termos de uso')),
                    TextButton(onPressed: () => _open('/privacidade'), child: const Text('Política de privacidade')),
                  ],
                ),
                if (_error != null && fieldErrors.isEmpty) ...[
                  const SizedBox(height: 8),
                  Text(_error!.message, style: TextStyle(color: Theme.of(context).colorScheme.error)),
                ],
                const SizedBox(height: 16),
                FilledButton(
                  onPressed: _busy ? null : _submit,
                  child: _busy
                      ? const SizedBox.square(dimension: 20, child: CircularProgressIndicator(strokeWidth: 2))
                      : const Text('Criar conta'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
