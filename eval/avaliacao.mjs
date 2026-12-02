// Regras de correção do conjunto de avaliação (sem rede: testadas com `node --test eval/`).

const fold = (text) =>
  text
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLowerCase();

/** "a|b" aceita qualquer uma das alternativas; comparação sem acento e sem maiúsculas. */
export function contains(text, expected) {
  const haystack = fold(text);
  return expected.split('|').some((option) => haystack.includes(fold(option)));
}

/** Corrige uma resposta do chat. Devolve a lista de falhas (vazia = passou). */
export function gradeChat(caso, message) {
  const failures = [];
  const content = message.content ?? '';
  for (const expected of caso.deveConter ?? []) {
    if (!contains(content, expected)) failures.push(`resposta não contém "${expected}"`);
  }
  for (const forbidden of caso.naoDeveConter ?? []) {
    if (contains(content, forbidden)) failures.push(`resposta contém "${forbidden}" (não deveria)`);
  }
  if (caso.fundamentacao && !caso.fundamentacao.includes(message.grounding)) {
    failures.push(`fundamentação ${message.grounding}, esperado ${caso.fundamentacao.join(' ou ')}`);
  }
  if (caso.paginasEsperadas?.length) {
    const cited = new Set((message.citations ?? []).flatMap((c) => range(c.page, c.pageEnd)));
    const missing = caso.paginasEsperadas.filter((p) => !cited.has(p));
    if (missing.length) failures.push(`não citou a(s) página(s) ${missing.join(', ')} (citou ${[...cited].join(', ') || 'nenhuma'})`);
  }
  if (caso.conhecimentoExternoSinalizado && message.grounding !== 'NotFound' && !message.usesExternalKnowledge) {
    failures.push('respondeu com conhecimento de fora sem sinalizar');
  }
  return failures;
}

/** Corrige o resultado de uma análise. */
export function gradeAnalysis(caso, analysis) {
  const failures = [];
  if (analysis.status !== 'Done') return [`análise terminou como ${analysis.status}: ${analysis.failureReason ?? ''}`];
  const text = analysis.result ?? '';
  for (const expected of caso.deveConter ?? []) {
    if (!contains(text, expected)) failures.push(`resultado não contém "${expected}"`);
  }
  for (const forbidden of caso.naoDeveConter ?? []) {
    if (contains(text, forbidden)) failures.push(`resultado contém "${forbidden}" (não deveria)`);
  }
  if (caso.citaPaginas && !/\[(?:p|pp|pág)\.?\s*\d+/i.test(text)) failures.push('resultado não cita páginas');
  return failures;
}

function range(start, end) {
  const pages = [];
  for (let p = start; p <= Math.max(start, end ?? start); p++) pages.push(p);
  return pages;
}
