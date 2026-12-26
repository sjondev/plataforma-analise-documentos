import 'package:analise_documentos/app/app.dart';
import 'package:analise_documentos/core/auth/token_store.dart';
import 'package:analise_documentos/core/providers.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  testWidgets('sem sessão guardada, o app abre na tela de entrar', (tester) async {
    await initializeDateFormatting('pt_BR');
    SharedPreferences.setMockInitialValues({});
    final prefs = await SharedPreferences.getInstance();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [preferencesProvider.overrideWithValue(prefs), tokenStoreProvider.overrideWithValue(MemoryTokenStore())],
        child: const PlataformaApp(),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Entrar'), findsWidgets);
    expect(find.text('Criar conta'), findsOneWidget);
    expect(find.text('Esqueci minha senha'), findsOneWidget);

    // Validação antes de chamar a API.
    await tester.tap(find.text('Entrar').last);
    await tester.pump();
    expect(find.text('Informe o e-mail.'), findsOneWidget);
    expect(find.text('Informe a senha.'), findsOneWidget);
  });
}
