// Carga de envio e processamento: vários PDFs enviados ao mesmo tempo, medindo o tempo até ficarem prontos.
// A API deve continuar respondendo rápido enquanto os workers processam (o painel é medido durante a carga).
// Uso: k6 run envio.js   (variáveis: VUS, ENVIOS_POR_VU, PDF)
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Trend, Counter } from 'k6/metrics';
import { BASE, createAccount, ensureLogin, csrf } from './lib.js';

const VUS = Number(__ENV.VUS || 5);
const file = __ENV.PDF || '../eval/documentos/politica-de-ferias.pdf';
const pdf = open(file, 'b');
const pronto = new Trend('tempo_ate_pronto', true);
const falhas = new Counter('documentos_com_falha');

export const options = {
  noCookiesReset: true, // a sessão (cookie) vale para todas as iterações da VU
  scenarios: {
    envio: { executor: 'per-vu-iterations', vus: VUS, iterations: Number(__ENV.ENVIOS_POR_VU || 4), maxDuration: '10m' },
    api_responde: { executor: 'constant-arrival-rate', rate: 5, timeUnit: '1s', duration: '1m', preAllocatedVUs: 5, exec: 'painel', startTime: '5s' },
  },
  thresholds: {
    'http_req_failed{scenario:envio}': ['rate<0.01'],
    'http_req_duration{name:envio}': ['p(95)<3000'],
    'http_req_duration{name:saude}': ['p(95)<300'],
    tempo_ate_pronto: ['p(95)<60000'],
    documentos_com_falha: ['count==0'],
  },
};

export function setup() {
  const accounts = [];
  for (let i = 0; i < VUS; i++) {
    accounts.push(createAccount(i));
    http.cookieJar().clear(BASE);
  }
  return { accounts };
}

export default function ({ accounts }) {
  ensureLogin(accounts[(__VU - 1) % accounts.length]);
  const started = Date.now();
  const res = http.post(`${BASE}/api/v1/documents?allowDuplicate=true`, { file: http.file(pdf, `carga-${__VU}-${__ITER}.pdf`, 'application/pdf') }, {
    headers: { 'X-XSRF-TOKEN': csrf() },
    tags: { name: 'envio' },
  });
  if (!check(res, { 'envio 201': (r) => r.status === 201 })) return;
  const id = res.json('id');
  for (let i = 0; i < 240; i++) {
    const status = http.get(`${BASE}/api/v1/documents/${id}`, { tags: { name: 'situacao' } }).json('status');
    if (status === 'Ready') {
      pronto.add(Date.now() - started);
      return;
    }
    if (status === 'Failed') {
      falhas.add(1);
      return;
    }
    sleep(0.5);
  }
  falhas.add(1);
}

// Enquanto os documentos processam, quem só navega não pode sentir lentidão.
export function painel() {
  check(http.get(`${BASE}/health/live`, { tags: { name: 'saude' } }), { 'api viva': (r) => r.status === 200 });
}
