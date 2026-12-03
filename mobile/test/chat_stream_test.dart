import 'package:analise_documentos/features/chat/chat_stream.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('separa os eventos e guarda o que ainda está chegando', () {
    const text =
        'event: sources\ndata: {"sources":[{"number":1,"documentId":"d","documentTitle":"Contrato","page":3,"pageEnd":3,'
        '"section":null,"excerpt":"trecho","isVisualElement":false}],"semanticSearchAvailable":true}\n\n'
        'event: delta\ndata: {"text":"O valor é"}\n\r\n'
        'event: delta\ndata: {"text":" R\$ 8';
    final parsed = parseSse(text);
    expect(parsed.events, hasLength(2));
    final sources = parsed.events[0] as ChatSources;
    expect(sources.sources.single.page, 3);
    expect((parsed.events[1] as ChatDelta).text, 'O valor é');
    expect(parsed.rest, startsWith('event: delta'));
  });

  test('evento malformado é ignorado', () {
    final parsed = parseSse('event: delta\ndata: {quebrado\n\nevent: error\ndata: {"message":"Provedor fora do ar"}\n\n');
    expect(parsed.events.single, isA<ChatFailure>());
    expect((parsed.events.single as ChatFailure).message, 'Provedor fora do ar');
  });
}
