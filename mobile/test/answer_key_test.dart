import 'package:analise_documentos/features/analyses/analyses_page.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('separa o gabarito do material de estudo e mantém material antigo inteiro', () {
    final split = splitAnswerKey('## Revisão\n- **P1.** O que é?\n\n## Gabarito\n- **P1.** Isto [p. 1].');
    expect(split.body, '## Revisão\n- **P1.** O que é?');
    expect(split.answerKey, '- **P1.** Isto [p. 1].');
    expect(splitAnswerKey('## Glossário\n- x').answerKey, isNull);
    final after = splitAnswerKey('## Gabarito\n- a\n\n## Depois\n- b');
    expect(after.body, '## Depois\n- b');
    expect(after.answerKey, '- a');
  });
}
