import { api, getCsrfToken, readProblem } from '../../services/api/client';
import { ApiError, NetworkError } from '../../services/api/errors';
import type { components } from '../../services/api/schema';

export type AiStatus = components['schemas']['AiStatusResponse'];
export type Coverage = components['schemas']['CoverageReport'];
export type PageCoverage = components['schemas']['PageCoverage'];
export type VisualElement = components['schemas']['ElementResponse'];
export type Analysis = components['schemas']['AnalysisResponse'];
export type AnalysisMode = components['schemas']['AnalysisMode'];
export type ConversationSummary = components['schemas']['ConversationSummary'];
export type ConversationDetail = components['schemas']['ConversationDetail'];
export type ChatMessage = components['schemas']['ChatMessageResponse'];
export type Citation = components['schemas']['Citation'];

export async function getAiStatus() {
  const { data } = await api.GET('/api/v1/ai/status');
  return data!;
}

export async function getCoverage(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/coverage', { params: { path: { documentId } } });
  return data!;
}

export async function getElements(documentId: string, page?: number) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/elements', { params: { path: { documentId }, query: { page } } });
  return data!;
}

export async function reanalyzeVisuals(documentId: string) {
  await api.POST('/api/v1/documents/{documentId}/elements/reanalyze', { params: { path: { documentId } } });
}

export async function reindex(documentId: string) {
  await api.POST('/api/v1/documents/{documentId}/index', { params: { path: { documentId } } });
}

export async function listAnalyses(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/analyses', { params: { path: { documentId } } });
  return data!;
}

export async function requestAnalysis(documentId: string, mode: AnalysisMode, instruction: string | null) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/analyses', {
    params: { path: { documentId } },
    body: { mode, instruction },
  });
  return data!;
}

export async function deleteAnalysis(documentId: string, analysisId: string) {
  await api.DELETE('/api/v1/documents/{documentId}/analyses/{analysisId}', { params: { path: { documentId, analysisId } } });
}

export async function listConversations(documentId: string) {
  const { data } = await api.GET('/api/v1/conversations', { params: { query: { documentId } } });
  return data!;
}

export async function getConversation(id: string) {
  const { data } = await api.GET('/api/v1/conversations/{id}', { params: { path: { id } } });
  return data!;
}

export async function createConversation(documentIds: string[]) {
  const { data } = await api.POST('/api/v1/conversations', { body: { documentIds, title: null } });
  return data!;
}

export async function deleteConversation(id: string) {
  await api.DELETE('/api/v1/conversations/{id}', { params: { path: { id } } });
}

export type ChatStreamEvent =
  | { type: 'sources'; sources: Citation[]; semanticSearchAvailable: boolean }
  | { type: 'delta'; text: string }
  | { type: 'error'; message: string; code?: string | null }
  | { type: 'done'; message: ChatMessage };

/**
 * Separa os eventos de um texto Server-Sent Events. Devolve os eventos completos e o resto (evento ainda chegando).
 * Exportado para os testes.
 */
export function parseSse(buffer: string): { events: ChatStreamEvent[]; rest: string } {
  const events: ChatStreamEvent[] = [];
  const normalized = buffer.replace(/\r\n/g, '\n');
  const blocks = normalized.split('\n\n');
  const rest = blocks.pop() ?? '';
  for (const block of blocks) {
    let name = 'message';
    const data: string[] = [];
    for (const line of block.split('\n')) {
      if (line.startsWith('event:')) name = line.slice(6).trim();
      else if (line.startsWith('data:')) data.push(line.slice(5).trimStart());
    }
    if (data.length === 0) continue;
    try {
      const payload = JSON.parse(data.join('\n')) as Record<string, unknown>;
      events.push({ ...payload, type: name } as ChatStreamEvent);
    } catch {
      // Evento malformado: ignora em vez de quebrar a conversa.
    }
  }
  return { events, rest };
}

/** Envia uma pergunta e entrega a resposta em pedaços, conforme a IA escreve. */
export async function askQuestion(
  conversationId: string,
  question: string,
  onEvent: (event: ChatStreamEvent) => void,
  signal: AbortSignal,
) {
  let response: Response;
  try {
    response = await fetch(`/api/v1/conversations/${encodeURIComponent(conversationId)}/messages`, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', Accept: 'text/event-stream', 'X-XSRF-TOKEN': await getCsrfToken() },
      body: JSON.stringify({ question }),
      signal,
    });
  } catch (error) {
    if (signal.aborted) throw error;
    throw new NetworkError();
  }
  if (!response.ok || !response.body) throw new ApiError(response.status, await readProblem(response));

  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
  let buffer = '';
  for (;;) {
    const { value, done } = await reader.read();
    if (done) break;
    const parsed = parseSse(buffer + value);
    buffer = parsed.rest;
    parsed.events.forEach(onEvent);
  }
  parseSse(buffer + '\n\n').events.forEach(onEvent);
}
