// Funções comuns dos testes de carga (k6). Cada usuário virtual (VU) tem o próprio cookie jar.
import http from 'k6/http';
import { check, fail, sleep } from 'k6';

export const BASE = __ENV.BASE_URL || 'http://127.0.0.1:3000';
export const MAILPIT = __ENV.MAILPIT_URL || 'http://127.0.0.1:8025';
export const PASSWORD = 'senha-forte-carga-123';

/** GET com nova tentativa quando o limitador da API responde 429 (respeita o Retry-After). */
export function getWithRetry(url, params) {
  for (let i = 0; i < 6; i++) {
    const res = http.get(url, params);
    if (res.status !== 429) return res;
    sleep(Number(res.headers['Retry-After'] || 5) + Math.random() * 3);
  }
  fail(`429 persistente em ${url}`);
}

export function csrf() {
  const res = getWithRetry(`${BASE}/api/v1/auth/csrf`, { tags: { name: 'csrf' } });
  if (res.status !== 200) fail(`csrf ${res.status}`);
  return res.json('token');
}

const json = (token) => ({ headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': token } });

/** Cria e confirma uma conta (chamado no setup, antes da carga). */
export function createAccount(i) {
  const email = `carga-${Date.now()}-${i}@exemplo.com`;
  const reg = http.post(`${BASE}/api/v1/auth/register`, JSON.stringify({ email, password: PASSWORD, displayName: `Carga ${i}` }), json(csrf()));
  if (reg.status >= 300) fail(`cadastro ${reg.status} ${reg.body}`);
  for (let t = 0; t < 40; t++) {
    const found = http.get(`${MAILPIT}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`).json('messages');
    if (found && found.length) {
      const text = http.get(`${MAILPIT}/api/v1/message/${found[0].ID}`).json('Text');
      const m = /confirmar-email\?userId=([^&\s]+)&(?:amp;)?token=([^\s"<]+)/.exec(text);
      if (!m) fail('link de confirmação não encontrado');
      const body = JSON.stringify({ userId: decodeURIComponent(m[1]), token: decodeURIComponent(m[2]) });
      const conf = http.post(`${BASE}/api/v1/auth/confirm-email`, body, json(csrf()));
      if (conf.status >= 300) fail(`confirmação ${conf.status} ${conf.body}`);
      return email;
    }
    sleep(0.5);
  }
  fail(`e-mail não chegou para ${email}`);
}

let loggedIn = false;
/** Entra uma vez por VU; os cookies ficam no jar do VU. */
export function ensureLogin(email) {
  if (loggedIn) return;
  const res = http.post(`${BASE}/api/v1/auth/login`, JSON.stringify({ email, password: PASSWORD, rememberMe: false }), json(csrf()));
  check(res, { 'login 200': (r) => r.status === 200 }) || fail(`login ${res.status}`);
  loggedIn = true;
}

export function postJson(path, body, name) {
  return http.post(`${BASE}${path}`, JSON.stringify(body), { ...json(csrf()), tags: { name } });
}
