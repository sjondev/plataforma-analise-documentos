import 'package:analise_documentos/features/reader/sentences.dart';
import 'package:flutter_test/flutter_test.dart';

// Mesmos casos de frontend/src/features/reader/speech.test.ts: o celular e o navegador
// precisam dividir igual para o "Ouvir" continuar na mesma frase em qualquer aparelho.
void main() {
  test('não corta em abreviações, iniciais nem números com ponto', () {
    expect(splitSentences('Conforme o Art. 5 da lei, J. Silva pagará R\$ 8.500,00 por mês. Sem distinção! E agora?'), [
      'Conforme o Art. 5 da lei, J. Silva pagará R\$ 8.500,00 por mês.',
      'Sem distinção!',
      'E agora?',
    ]);
  });

  test('título numa linha própria vira uma frase separada', () {
    const page =
        'Cláusula segunda: pagamento\nO valor mensal será de R\$ 8.500,00, pago até o quinto dia útil de cada mês,\nmediante emissão de nota fiscal.';
    expect(splitSentences(page), [
      'Cláusula segunda: pagamento',
      'O valor mensal será de R\$ 8.500,00, pago até o quinto dia útil de cada mês, mediante emissão de nota fiscal.',
    ]);
  });

  test('corta frases longas em vírgulas sem perder texto', () {
    final long = '${'palavra ' * 30}, ${'outra ' * 40}fim.';
    final parts = splitSentences(long, maxLength: 120);
    expect(parts.every((p) => p.length <= 120), isTrue);
    expect(parts.join(' ').replaceAll(RegExp(r'\s+'), ' '), long.replaceAll(RegExp(r'\s+'), ' ').trim());
  });

  test('texto vazio não gera frases', () {
    expect(splitSentences('   \n '), isEmpty);
  });
}
