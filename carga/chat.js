// Carga do chat com IA. ATENÇÃO: gera custo no provedor de IA (cada pergunta é uma chamada paga).
// Só roda com CONFIRMAR_CUSTO=sim e com a chave de IA configurada no ambiente.
// Uso: k6 run -e CONFIRMAR_CUSTO=sim chat.js   (variáveis: VUS, PERGUNTAS_POR_VU)
import http from 'k6/http';
import { check, fail, sleep } from 'k6';
import { BASE, createAccount, ensureLogin, csrf, postJson } from './lib.js';

const VUS = Number(__ENV.VUS || 3);
const pdf = open('../eval/documentos/relatorio-de-vendas-2024.pdf', 'b');

export const options = {
  noCookiesReset: true, // a sessão (cookie) vale para todas as iterações da VU
  scenarios: { chat: { executor: 'per-vu-iterations', vus: VUS, iterations: Number(__ENV.PERGUNTAS_POR_VU || 3), maxDuration: '10m' } },
  thresholds: { http_req_failed: ['rate<0.05'], 'http_req_duration{name:pergunta}': ['p(95)<30000'] },
};

export function setup() {
  if (__ENV.CONFIRMAR_CUSTO !== 'sim') fail('Este teste gera custo de IA. Rode com -e CONFIRMAR_CUSTO=sim.');
  const accounts = [];
  for (let i = 0; i < VUS; i++) {
    accounts.push(createAccount(i));
    http.cookieJar().clear(BASE);
  }
  return { accounts };
}

let conversationId = null;
export default function ({ accounts }) {
  ensureLogin(accounts[(__VU - 1) % accounts.length]);
  if (!http.get(`${BASE}/api/v1/ai/status`).json('configured')) fail('IA não configurada neste ambiente.');
  if (!conversationId) {
    const up = http.post(`${BASE}/api/v1/documents?allowDuplicate=true`, { file: http.file(pdf, 'relatorio.pdf', 'application/pdf') }, { headers: { 'X-XSRF-TOKEN': csrf() } });
    const docId = up.json('id');
    for (let i = 0; i < 120; i++) {
      const d = http.get(`${BASE}/api/v1/documents/${docId}`).json();
      if (d.status === 'Ready' && d.indexStatus === 'Indexed') break;
      sleep(1);
    }
    conversationId = postJson('/api/v1/conversations', { documentIds: [docId] }, 'conversa').json('id');
  }
  const res = postJson(`/api/v1/conversations/${conversationId}/messages`, { question: 'Qual foi a receita total de 2024 e de onde veio o crescimento?' }, 'pergunta');
  check(res, { 'resposta completa': (r) => r.status === 200 && r.body.includes('event: done') });
  sleep(2);
}
