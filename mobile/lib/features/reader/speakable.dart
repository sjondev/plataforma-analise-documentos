// Números de documento (CPF, RG, CNPJ, CEP) lidos como números grandes soam errado ("493 milhões...").
// Aqui viram dígitos com pausa entre os grupos: "493.824.838-70" → "4 9 3, 8 2 4, 8 3 8, traço 7 0".
// Mesma regra da web (frontend/src/features/reader/speakable.ts) e do áudio baixável (AudioText.SpellDigits).

final _documentNumber = RegExp(
  r'(?<![\d.,/-])(?:\d{2,3}(?:\.\d{3}){2}(?:\/\d{4})?-[\dXx]{1,2}|\d{1,2}\.\d{3}\.\d{3}-[\dXx]|\d{5}-\d{3})(?![\d.,/-]\d|\d)',
);
final _labeledNumber = RegExp(
  r'(\b(?:CPF|CNPJ|RG|CEP|PIS|NIS|CNH|RENAVAM|matr[íi]cula)(?:\s*(?:n[º°.]|número))?\s*:?\s*)(\d{5,14})(?![.,/-]?\d)',
  caseSensitive: false,
);

String spellDigits(String value) {
  final out = StringBuffer();
  for (final c in value.split('')) {
    final text = out.toString();
    if (RegExp(r'\d').hasMatch(c)) {
      out.write(text.isEmpty || text.endsWith(' ') ? c : ' $c');
    } else if (c == 'x' || c == 'X') {
      out.write(' xis');
    } else if (c == '.' || c == ' ') {
      out.write(',');
    } else if (c == '-') {
      out.write(', traço');
    } else if (c == '/') {
      out.write(', barra');
    }
  }
  return out.toString().trim().replaceAll(',,', ',');
}

/// Prepara uma frase para a voz do aparelho (só o que a voz lê; o texto mostrado na tela não muda).
String speakable(String sentence) => sentence
    .replaceAllMapped(_labeledNumber, (m) => m[1]! + spellDigits(m[2]!))
    .replaceAllMapped(_documentNumber, (m) => spellDigits(m[0]!));
