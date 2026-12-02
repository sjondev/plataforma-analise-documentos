#!/usr/bin/env node
// Executa o conjunto de avaliação contra uma instalação real da plataforma, com a IA real.
// CUSTA DINHEIRO (tokens do provedor de IA). Uso:
//   EVAL_EMAIL=... EVAL_PASSWORD=... [EVAL_URL=http://localhost:3000] node eval/executar.mjs [--manter]
// A conta precisa existir e estar confirmada. Por padrão os documentos enviados são apagados no fim.
import { readFile, mkdir, writeFile } from 'node:fs/promises';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gradeAnalysis, gradeChat } from './avaliacao.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const base = (process.env.EVAL_URL ?? 'http://localhost:3000').replace(/\/$/, '');
const keep = process.argv.includes('--manter');
const cookies = new Map();
let csrf = '';

async function http(path, { method = 'GET', json, form, accept } = {}) {
  const headers = { Cookie: [...cookies].map(([k, v]) => `${k}=${v}`).join('; ') };
  if (method !== 'GET') headers['X-XSRF-TOKEN'] = csrf;
  if (json !== undefined) headers['Content-Type'] = 'application/json';
  if (accept) headers.Accept = accept;
  const response = await fetch(base + path, { method, headers, body: json !== undefined ? JSON.stringify(json) : form, redirect: 'manual' });
  for (const cookie of response.headers.getSetCookie()) {
    const [pair] = cookie.split(';');
    const index = pair.indexOf('=');
    cookies.set(pair.slice(0, index), pair.slice(index + 1));
  }
  return response;
}

async function ok(response, what) {
  if (response.ok) return response;
  const body = await response.text();
  throw new Error(`${what}: HTTP ${response.status} ${body.slice(0, 300)}`);
}

async function refreshCsrf() {
  csrf = (await (await ok(await http('/api/v1/auth/csrf'), 'csrf')).json()).token;
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function waitReady(id) {
  for (let i = 0; i < 600; i++) {
    const doc = await (await ok(await http(`/api/v1/documents/${id}`), 'documento')).json();
    if (doc.status === 'Failed') throw new Error(`Processamento falhou: ${doc.failureReason}`);
    if (doc.status === 'Ready' && doc.indexStatus === 'Indexed' && !['Running', 'NotStarted'].includes(doc.visualStatus)) return doc;
    if (doc.indexStatus === 'Failed') throw new Error(`Índice falhou: ${doc.indexFailureReason}`);
    await sleep(1000);
  }
  throw new Error('Tempo esgotado esperando o documento ficar pronto.');
}

async function ask(conversationId, question) {
  const response = await ok(
    await http(`/api/v1/conversations/${conversationId}/messages`, { method: 'POST', json: { question }, accept: 'text/event-stream' }),
    'chat',
  );
  const text = await response.text();
  let done = null;
  let error = null;
  for (const block of text.split('\n\n')) {
    const event = /^event: (.*)$/m.exec(block)?.[1];
    const data = /^data: (.*)$/m.exec(block)?.[1];
    if (!event || !data) continue;
    if (event === 'done') done = JSON.parse(data).message;
    if (event === 'error') error = JSON.parse(data).message;
  }
  if (!done) throw new Error(`Resposta sem evento final${error ? `: ${error}` : ''}`);
  return done;
}

async function main() {
  const email = process.env.EVAL_EMAIL;
  const password = process.env.EVAL_PASSWORD;
  if (!email || !password) {
    console.error('Defina EVAL_EMAIL e EVAL_PASSWORD (conta confirmada na plataforma).');
    process.exit(2);
  }
  const casos = JSON.parse(await readFile(join(here, 'casos.json'), 'utf8'));

  await refreshCsrf();
  await ok(await http('/api/v1/auth/login', { method: 'POST', json: { email, password, rememberMe: false } }), 'login');
  await refreshCsrf();

  const statusBefore = await (await ok(await http('/api/v1/ai/status'), 'status da IA')).json();
  if (!statusBefore.configured) {
    console.error(`IA não configurada: ${statusBefore.reason}`);
    process.exit(2);
  }
  console.log(`Provedor ${statusBefore.provider}, modelo ${statusBefore.model}. Gasto no mês até agora: US$ ${statusBefore.usage.spentThisMonthUsd.toFixed(4)}`);

  // Envia cada documento uma vez.
  const names = [...new Set([...casos.chat, ...casos.analises].map((c) => c.documento))];
  const ids = {};
  for (const name of names) {
    const form = new FormData();
    form.append('file', new Blob([await readFile(join(here, 'documentos', name))], { type: 'application/pdf' }), name);
    const doc = await (await ok(await http('/api/v1/documents?allowDuplicate=true', { method: 'POST', form }), `envio de ${name}`)).json();
    ids[name] = doc.id;
    console.log(`Enviado ${name}; esperando processamento e índice...`);
  }
  for (const name of names) await waitReady(ids[name]);

  const results = [];
  for (const caso of casos.chat) {
    const started = Date.now();
    try {
      const conversation = await (
        await ok(await http('/api/v1/conversations', { method: 'POST', json: { documentIds: [ids[caso.documento]] } }), 'conversa')
      ).json();
      const message = await ask(conversation.id, caso.pergunta);
      const failures = gradeChat(caso, message);
      results.push({ tipo: 'chat', id: caso.id, passou: failures.length === 0, falhas: failures, resposta: message.content, fundamentacao: message.grounding, referencias: message.citations.map((c) => c.page), ms: Date.now() - started });
    } catch (e) {
      results.push({ tipo: 'chat', id: caso.id, passou: false, falhas: [String(e.message ?? e)], ms: Date.now() - started });
    }
    console.log(`${results.at(-1).passou ? 'OK  ' : 'FALHA'} chat ${caso.id} ${results.at(-1).falhas.join('; ')}`);
  }

  for (const caso of casos.analises) {
    const started = Date.now();
    try {
      const documentId = ids[caso.documento];
      let analysis = await (
        await ok(
          await http(`/api/v1/documents/${documentId}/analyses`, { method: 'POST', json: { mode: caso.modo, instruction: caso.instrucao ?? null } }),
          'análise',
        )
      ).json();
      while (analysis.status === 'Queued' || analysis.status === 'Running') {
        await sleep(2000);
        analysis = await (await ok(await http(`/api/v1/documents/${documentId}/analyses/${analysis.id}`), 'análise')).json();
      }
      const failures = gradeAnalysis(caso, analysis);
      results.push({ tipo: 'análise', id: caso.id, passou: failures.length === 0, falhas: failures, resposta: analysis.result, ms: Date.now() - started });
    } catch (e) {
      results.push({ tipo: 'análise', id: caso.id, passou: false, falhas: [String(e.message ?? e)], ms: Date.now() - started });
    }
    console.log(`${results.at(-1).passou ? 'OK  ' : 'FALHA'} análise ${caso.id} ${results.at(-1).falhas.join('; ')}`);
  }

  const statusAfter = await (await ok(await http('/api/v1/ai/status'), 'status da IA')).json();
  const cost = statusAfter.usage.spentThisMonthUsd - statusBefore.usage.spentThisMonthUsd;
  const passed = results.filter((r) => r.passou).length;

  if (!keep) {
    for (const id of Object.values(ids)) await http(`/api/v1/documents/${id}`, { method: 'DELETE' });
  }

  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  await mkdir(join(here, 'resultados'), { recursive: true });
  const report = { data: new Date().toISOString(), provedor: statusAfter.provider, modelo: statusAfter.model, custoUsd: cost, passou: passed, total: results.length, resultados: results };
  await writeFile(join(here, 'resultados', `${stamp}.json`), JSON.stringify(report, null, 2));
  console.log(`\n${passed} de ${results.length} casos passaram. Custo estimado desta execução: US$ ${cost.toFixed(4)}.`);
  console.log(`Detalhes: eval/resultados/${stamp}.json`);
  process.exit(passed === results.length ? 0 : 1);
}

main().catch((e) => {
  console.error(e.message ?? e);
  process.exit(2);
});
