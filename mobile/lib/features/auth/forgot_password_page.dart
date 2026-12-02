import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';

/// Pede o link de nova senha. A troca acontece pelo link do e-mail, que abre o app web.
class ForgotPasswordPage extends ConsumerStatefulWidget {
  const ForgotPasswordPage({super.key});

  @override
  ConsumerState<ForgotPasswordPage> createState() => _ForgotPasswordPageState();
}

class _ForgotPasswordPageState extends ConsumerState<ForgotPasswordPage> {
  final _email = TextEditingController();
  bool _busy = false;
  bool _sent = false;
  String? _error;

  @override
  void dispose() {
    _email.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_email.text.contains('@')) {
      setState(() => _error = 'Informe um e-mail válido.');
      return;
    }

    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(apiProvider).auth.postApiV1AuthForgotPassword(body: EmailOnlyRequest(email: _email.text.trim()));
      setState(() => _sent = true);
    } catch (e) {
      setState(() => _error = ApiError.from(e).message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Esqueci minha senha')),
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: _sent
              ? const Text(
                  'Se existir uma conta com esse e-mail, enviamos um link para criar uma nova senha. '
                  'O link vale por 2 horas e abre no navegador.',
                )
              : Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    const Text('Informe o e-mail da conta. Vamos enviar um link para criar uma nova senha.'),
                    const SizedBox(height: 16),
                    TextField(
                      controller: _email,
                      decoration: InputDecoration(labelText: 'E-mail', errorText: _error),
                      keyboardType: TextInputType.emailAddress,
                      onSubmitted: (_) => _submit(),
                    ),
                    const SizedBox(height: 16),
                    FilledButton(onPressed: _busy ? null : _submit, child: const Text('Enviar link')),
                  ],
                ),
        ),
      ),
    );
  }
}
