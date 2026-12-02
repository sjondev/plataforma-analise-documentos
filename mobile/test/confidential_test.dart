import 'package:analise_documentos/core/api/generated/api_client.dart';
import 'package:analise_documentos/features/confidential/confidential_page.dart';
import 'package:analise_documentos/features/confidential/screen_guard.dart';
import 'package:analise_documentos/features/reader/listening.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

ConfidentialTermResponse _term({required bool needs}) => ConfidentialTermResponse(
  term: 'modo-sigiloso',
  version: 1,
  title: 'Termo do modo sigiloso',
  text: '- O PDF não é enviado ao servidor.',
  acceptedVersion: needs ? null : 1,
  acceptedAt: needs ? null : DateTime.utc(2026, 12, 2, 12),
  needsAcceptance: needs,
);

Widget _app(ConfidentialTermResponse term) => ProviderScope(
  overrides: [confidentialTermProvider.overrideWith((ref) async => term)],
  child: const MaterialApp(home: ConfidentialPage()),
);

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  test('modo sigiloso só usa voz em português que funciona sem internet', () {
    final voices = <Object?>[
      {'name': 'pt-br-x-afs-network', 'locale': 'pt-BR', 'network_required': '1', 'features': ''},
      {'name': 'pt-br-x-afs-local', 'locale': 'pt-BR', 'network_required': '0', 'features': ''},
      {'name': 'pt-pt-x-local', 'locale': 'pt-PT', 'network_required': '0', 'features': ''},
      {'name': 'en-us-x-local', 'locale': 'en-US', 'network_required': '0', 'features': ''},
    ];
    expect(pickLocalVoice(voices), {'name': 'pt-br-x-afs-local', 'locale': 'pt-BR'});
    expect(pickLocalVoice([voices.first]), isNull);
    expect(
      pickLocalVoice([
        {'name': 'x', 'locale': 'pt-BR', 'network_required': '0', 'features': 'notInstalled'},
      ]),
      isNull,
    );
    // iPhone: vozes não informam rede (todas são do aparelho) e trazem o identificador.
    expect(
      pickLocalVoice([
        {'name': 'Luciana', 'locale': 'pt-BR', 'identifier': 'com.apple.voice.compact.pt-BR.Luciana'},
      ])?['identifier'],
      'com.apple.voice.compact.pt-BR.Luciana',
    );
  });

  test('proteção da tela liga e desliga pelo canal nativo e tolera falta de suporte', () async {
    const channel = MethodChannel('teste/tela');
    final calls = <Object?>[];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, (call) async {
      calls.add('${call.method}:${call.arguments}');
      return 'bloqueada';
    });
    final guard = ScreenGuard(methods: channel);
    expect(await guard.protect(true), 'bloqueada');
    expect(await guard.protect(false), 'bloqueada');
    expect(calls, ['proteger:true', 'proteger:false']);

    expect(await ScreenGuard(methods: const MethodChannel('teste/sem-suporte')).protect(true), isNull);
  });

  testWidgets('pede o termo antes de deixar escolher o PDF', (tester) async {
    await tester.pumpWidget(_app(_term(needs: true)));
    await tester.pumpAndSettle();
    expect(find.text('Termo do modo sigiloso'), findsOneWidget);
    expect(find.text('Li e aceito'), findsOneWidget);
    expect(find.text('Escolher PDF do aparelho'), findsNothing);
  });

  testWidgets('com o termo aceito, mostra a data do aceite e o botão de escolher o PDF', (tester) async {
    await tester.pumpWidget(_app(_term(needs: false)));
    await tester.pumpAndSettle();
    expect(find.text('Li e aceito'), findsNothing);
    expect(find.textContaining('versão 1'), findsOneWidget);
    expect(find.text('Escolher PDF do aparelho'), findsOneWidget);
  });
}
