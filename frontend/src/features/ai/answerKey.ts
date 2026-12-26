/**
 * O material de estudo (prompt analysis@3) termina com "## Gabarito". A tela separa essa parte para a pessoa tentar
 * responder antes de ver. Materiais antigos (analysis@2) não têm gabarito: devolve o texto inteiro e `null`.
 */
export function splitAnswerKey(text: string): { body: string; answerKey: string | null } {
  const match = /^##\s+Gabarito\s*$/im.exec(text);
  if (!match) return { body: text, answerKey: null };
  const after = text.slice(match.index + match[0].length);
  // Para no próximo título de mesmo nível, se a IA tiver escrito algo depois do gabarito.
  const next = /^##\s+\S/m.exec(after);
  const answerKey = (next ? after.slice(0, next.index) : after).trim();
  const body = (text.slice(0, match.index) + (next ? after.slice(next.index) : '')).trim();
  return { body, answerKey: answerKey.length > 0 ? answerKey : null };
}
