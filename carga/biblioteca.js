// Carga de leitura: navegação comum de quem usa o app (início, biblioteca, documento, páginas, busca).
// Uso: k6 run biblioteca.js   (variáveis: BASE_URL, MAILPIT_URL, VUS, DURACAO)
import http from 'k6/http';
import { check, sleep } from 'k6';
import { BASE, createAccount, ensureLogin, csrf } from './lib.js';

const VUS = Number(__ENV.VUS || 30);
const pdf = open('../eval/documentos/relatorio-de-vendas-2024.pdf', 'b');

export const options = {
  noCookiesReset: true, // a sessão (cookie) vale para todas as iterações da VU
  scenarios: {
    navegar: { executor: 'ramping-vus', stages: [{ duration: '20s', target: VUS }, { duration: __ENV.DURACAO || '1m', target: VUS }, { duration: '10s', target: 0 }] },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    'http_req_duration{name:documentos}': ['p(95)<500'],
    'http_req_duration{name:painel}': ['p(95)<800'],
    'http_req_duration{name:paginas}': ['p(95)<500'],
    'http_req_duration{name:busca}': ['p(95)<1000'],
  },
};

export function setup() {
  // Uma conta por VU: a API limita requisições por usuário (Security:RequestsPerMinute, padrão 300/min),
  // então várias VUs na mesma conta mediriam o limitador, não a API. O cadastro exige AUTH_ATTEMPTS_PER_MINUTE alto.
  const accounts = [];
  const n = VUS;
  for (let i = 0; i < n; i++) {
    const email = createAccount(i);
    http.cookieJar().clear(BASE);
    accounts.push(email);
  }
  return { accounts };
}

let docId = null;
export default function ({ accounts }) {
  sleep(Math.random());
  const email = accounts[(__VU - 1) % accounts.length];
  ensureLogin(email);
  if (!docId) {
    const list = http.get(`${BASE}/api/v1/documents?pageSize=1`).json('items');
    if (list && list.length) docId = list[0].id;
    else {
      const res = http.post(`${BASE}/api/v1/documents?allowDuplicate=true`, { file: http.file(pdf, 'relatorio.pdf', 'application/pdf') }, { headers: { 'X-XSRF-TOKEN': csrf() }, tags: { name: 'envio' } });
      docId = res.json('id');
      sleep(5);
    }
  }
  check(http.get(`${BASE}/api/v1/dashboard`, { tags: { name: 'painel' } }), { painel: (r) => r.status === 200 });
  check(http.get(`${BASE}/api/v1/documents?page=1&pageSize=20&sort=recent`, { tags: { name: 'documentos' } }), { documentos: (r) => r.status === 200 });
  check(http.get(`${BASE}/api/v1/documents/${docId}`, { tags: { name: 'documento' } }), { documento: (r) => r.status === 200 });
  check(http.get(`${BASE}/api/v1/documents/${docId}/pages?from=1&to=2`, { tags: { name: 'paginas' } }), { paginas: (r) => r.status === 200 });
  check(http.get(`${BASE}/api/v1/search?q=receita`, { tags: { name: 'busca' } }), { busca: (r) => r.status === 200 });
  sleep(1 + Math.random() * 2);
}
