/// Divide o texto de uma página em frases para o "Ouvir".
///
/// Mesma regra do app web (frontend/src/features/reader/speech.ts): o número da frase salvo no
/// progresso aponta para a mesma frase no celular e no navegador.
library;

const _abbreviations = {
  'art', 'arts', 'sr', 'sra', 'srs', 'dr', 'dra', 'drs', 'prof', 'profa', 'av', 'n', 'nº', 'no', 'p', 'pp', 'pág', //
  'págs', 'fl', 'fls', 'inc', 'par', 'cap', 'ex', 'obs', 'etc', 'ltda', 'cia', 'tel', 'vol', 'ed', 'jan', 'fev', 'mar',
  'abr', 'mai', 'jun', 'jul', 'ago', 'set', 'out', 'nov', 'dez', 'min', 'máx', 'aprox', 'adv', 'dir', 'des', 'exa',
  'exmo', 'ilmo', 'v', 'vs',
};

final _sentenceEnd = RegExp(r'''([.!?…]+["'”’)\]]*)\s+(?=["“'(]?[A-ZÁÉÍÓÚÂÊÔÃÕÀÇ0-9])''');
final _startsUpper = RegExp(r'^[A-ZÁÉÍÓÚÂÊÔÃÕÀÇ0-9"“]');
final _startsUpperNoDigit = RegExp(r'^[A-ZÁÉÍÓÚÂÊÔÃÕÀÇ"“]');
final _endsPunct = RegExp(r'[.,;:!?…-]$');
final _endsSentence = RegExp(r'''[.!?…:]["'”’)\]]*$''');
final _lastWord = RegExp(r'([\p{L}º]+)\.$', unicode: true);
final _upper = RegExp(r'\p{Lu}', unicode: true);

List<String> _paragraphs(String text) {
  final lines = text.split(RegExp(r'\r?\n')).map((l) => l.replaceAll(RegExp(r'\s+'), ' ').trim()).where((l) => l.isNotEmpty).toList();
  final result = <String>[];
  var current = '';
  for (var i = 0; i < lines.length; i++) {
    final line = lines[i];
    current = current.isEmpty ? line : '$current $line';
    final next = i + 1 < lines.length ? lines[i + 1] : null;
    final heading = line.length < 60 && !_endsPunct.hasMatch(line) && next != null && _startsUpper.hasMatch(next);
    if (heading || (_endsSentence.hasMatch(line) && next != null && _startsUpperNoDigit.hasMatch(next))) {
      result.add(current);
      current = '';
    }
  }

  if (current.isNotEmpty) result.add(current);
  return result;
}

List<String> _splitParagraph(String text) {
  final parts = <String>[];
  var start = 0;
  for (final match in _sentenceEnd.allMatches(text)) {
    final punct = match.group(1)!;
    final end = match.start + punct.length;
    final before = text.substring(start, match.start + 1);
    final lastWord = _lastWord.firstMatch(before)?.group(1)?.toLowerCase();
    // Não corta em abreviações ("Art.") nem em iniciais ("J. Silva").
    if (lastWord != null &&
        punct.startsWith('.') &&
        (_abbreviations.contains(lastWord) ||
            (lastWord.characters1 == 1 && before.length >= 2 && _upper.hasMatch(before[before.length - 2])))) {
      continue;
    }

    parts.add(text.substring(start, end).trim());
    start = end;
  }

  final rest = text.substring(start).trim();
  if (rest.isNotEmpty) parts.add(rest);
  return parts;
}

/// Frases curtas para ler em voz alta (frases longas são cortadas em pausas naturais).
List<String> splitSentences(String text, {int maxLength = 220}) {
  final result = <String>[];
  for (final piece in _paragraphs(text).expand(_splitParagraph)) {
    if (piece.length <= maxLength) {
      // Junta "frases" muito curtas (ex.: "1.") com a seguinte para não picotar a leitura.
      final previous = result.isEmpty ? null : result.last;
      if (previous != null && previous.length < 12 && RegExp(r'[.!?…]$').hasMatch(previous)) {
        result[result.length - 1] = '$previous $piece';
      } else {
        result.add(piece);
      }
      continue;
    }

    var rest = piece;
    while (rest.length > maxLength) {
      final window = rest.substring(0, maxLength);
      final cut = [window.lastIndexOf(', '), window.lastIndexOf('; '), window.lastIndexOf(': ')].reduce((a, b) => a > b ? a : b);
      final space = window.lastIndexOf(' ');
      final at = cut > maxLength * 0.4 ? cut + 1 : (space > 0 ? space : maxLength);
      result.add(rest.substring(0, at).trim());
      rest = rest.substring(at).trim();
    }

    if (rest.isNotEmpty) result.add(rest);
  }

  return result;
}

extension on String {
  /// Quantidade de caracteres (code points), como o `length` de uma letra acentuada no JavaScript.
  int get characters1 => runes.length;
}
