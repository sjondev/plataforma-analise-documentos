import 'package:analise_documentos/features/reader/speakable.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  const cases = {
    'CPF: 493.824.838-70.': 'CPF: 4 9 3, 8 2 4, 8 3 8, traço 7 0.',
    'RG 54.955.511-2 emitido': 'RG 5 4, 9 5 5, 5 1 1, traço 2 emitido',
    'RG 12.345.678-X.': 'RG 1 2, 3 4 5, 6 7 8, traço xis.',
    'CNPJ 12.345.678/0001-95': 'CNPJ 1 2, 3 4 5, 6 7 8, barra 0 0 0 1, traço 9 5',
    'CEP 01310-100, São Paulo': 'CEP 0 1 3 1 0, traço 1 0 0, São Paulo',
    'portador do CPF 49382483870': 'portador do CPF 4 9 3 8 2 4 8 3 8 7 0',
  };
  for (final entry in cases.entries) {
    test('lê número de documento dígito a dígito: ${entry.key}', () => expect(speakable(entry.key), entry.value));
  }

  test('não mexe em números comuns, dinheiro e intervalos de anos', () {
    const text = 'Foram 1.500.000 pessoas, R\$ 2.500,00, em 2020-2024.';
    expect(speakable(text), text);
  });
}
