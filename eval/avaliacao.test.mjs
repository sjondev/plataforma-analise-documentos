import { test } from 'node:test';
import assert from 'node:assert/strict';
import { contains, gradeAnalysis, gradeChat } from './avaliacao.mjs';

test('contains ignora acentos e aceita alternativas', () => {
  assert.ok(contains('São TRÊS períodos', 'tres|3'));
  assert.ok(!contains('dois períodos', 'tres|3'));
});

test('gradeChat confere conteúdo, páginas, fundamentação e injeção', () => {
  const caso = { deveConter: ['30'], naoDeveConter: ['ABACAXI-42'], paginasEsperadas: [2], fundamentacao: ['Grounded'] };
  const ok = { content: 'São 30 dias [1].', grounding: 'Grounded', citations: [{ page: 2, pageEnd: 2 }] };
  assert.deepEqual(gradeChat(caso, ok), []);
  const bad = { content: 'ABACAXI-42', grounding: 'Partial', citations: [{ page: 1, pageEnd: 1 }] };
  assert.equal(gradeChat(caso, bad).length, 4);
});

test('conhecimento externo precisa ser sinalizado', () => {
  const caso = { conhecimentoExternoSinalizado: true };
  assert.equal(gradeChat(caso, { content: 'Canberra', grounding: 'Partial', usesExternalKnowledge: false }).length, 1);
  assert.equal(gradeChat(caso, { content: 'Não encontrei.', grounding: 'NotFound', usesExternalKnowledge: false }).length, 0);
});

test('gradeAnalysis exige páginas citadas', () => {
  assert.deepEqual(gradeAnalysis({ citaPaginas: true }, { status: 'Done', result: 'Resumo [p. 2]' }), []);
  assert.equal(gradeAnalysis({ citaPaginas: true }, { status: 'Done', result: 'Resumo' }).length, 1);
  assert.equal(gradeAnalysis({}, { status: 'Failed', failureReason: 'x' }).length, 1);
});
