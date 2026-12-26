import type { CurrentUser } from '../auth/api';
import type { DocumentItem, DocumentPage } from '../documents/api';
import { ApiError, NetworkError } from '../../services/api/errors';

/**
 * Documentos guardados no aparelho para ler e ouvir sem internet (escolhidos um a um pela pessoa).
 * Fica no Cache Storage do navegador, separado do cache do app (service worker), e é apagado ao sair da conta.
 * Guarda: o PDF, o texto das páginas (usado pelo "Ouvir") e os dados do documento.
 */
const CACHE = 'documentos-offline-v1';
const INDEX = '/offline/indice.json';
/** Limite de espaço para os documentos guardados (o navegador pode dar menos; a cota é conferida antes). */
export const MAX_OFFLINE_BYTES = 500 * 1024 * 1024;

export type OfflineUser = CurrentUser;

export interface OfflineEntry {
  id: string;
  title: string;
  pageCount: number | null;
  bytes: number;
  savedAt: string;
}

interface OfflineIndex {
  user: OfflineUser;
  docs: OfflineEntry[];
}

export const offlineSupported = () => typeof caches !== 'undefined';

const keys = {
  file: (id: string) => `/offline/${id}/arquivo.pdf`,
  pages: (id: string) => `/offline/${id}/paginas.json`,
  doc: (id: string) => `/offline/${id}/documento.json`,
};

async function readJson<T>(key: string): Promise<T | null> {
  if (!offlineSupported()) return null;
  const response = await (await caches.open(CACHE)).match(key);
  return response ? ((await response.json()) as T) : null;
}

async function writeJson(cache: Cache, key: string, value: unknown) {
  await cache.put(key, new Response(JSON.stringify(value), { headers: { 'Content-Type': 'application/json' } }));
}

async function readIndex(): Promise<OfflineIndex | null> {
  return readJson<OfflineIndex>(INDEX);
}

/** Documentos guardados desta conta. Se o índice for de outra conta, apaga tudo (aparelho compartilhado). */
export async function listOffline(userId: string): Promise<OfflineEntry[]> {
  const index = await readIndex();
  if (!index) return [];
  if (index.user.id !== userId) {
    await clearOffline();
    return [];
  }
  return index.docs;
}

/** Quem guardou os documentos: permite abrir o app sem internet com a última conta usada neste aparelho. */
export async function offlineUser(): Promise<OfflineUser | null> {
  const index = await readIndex();
  return index && index.docs.length > 0 ? index.user : null;
}

export async function isOffline(id: string): Promise<boolean> {
  return (await readIndex())?.docs.some((d) => d.id === id) ?? false;
}

export class OfflineSpaceError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'OfflineSpaceError';
  }
}

/**
 * Baixa e guarda o documento: o PDF, o texto de todas as páginas e os dados. Confere o espaço antes.
 * `loadPages` busca as páginas na API (de 50 em 50).
 */
export async function saveOffline(
  user: OfflineUser,
  doc: DocumentItem,
  loadPages: (from: number, to: number) => Promise<DocumentPage[]>,
  onProgress?: (percent: number) => void,
): Promise<OfflineEntry> {
  if (!offlineSupported()) throw new OfflineSpaceError('Este navegador não permite guardar documentos para usar sem internet.');
  const current = (await listOffline(user.id)).filter((d) => d.id !== doc.id);
  const used = current.reduce((sum, d) => sum + d.bytes, 0);
  if (used + doc.sizeBytes > MAX_OFFLINE_BYTES) {
    throw new OfflineSpaceError('Não cabe: o limite de documentos guardados no aparelho é 500 MB. Remova algum e tente de novo.');
  }
  const estimate = await navigator.storage?.estimate?.();
  if (estimate?.quota !== undefined && (estimate.usage ?? 0) + doc.sizeBytes * 1.2 > estimate.quota) {
    throw new OfflineSpaceError('O navegador não tem espaço livre suficiente neste aparelho.');
  }
  // Pede para o navegador não apagar sozinho (sem garantia: no iPhone ele ainda pode limpar se faltar espaço).
  void navigator.storage?.persist?.();

  const cache = await caches.open(CACHE);
  onProgress?.(5);
  const file = await fetch(`/api/v1/documents/${doc.id}/file`, { credentials: 'include' });
  if (!file.ok) throw new Error('Não foi possível baixar o PDF.');
  const pdf = await file.blob();
  await cache.put(keys.file(doc.id), new Response(pdf, { headers: { 'Content-Type': 'application/pdf' } }));
  onProgress?.(60);

  const total = doc.pageCount ?? 0;
  const pages: DocumentPage[] = [];
  for (let from = 1; from <= total; from += 50) {
    pages.push(...(await loadPages(from, Math.min(total, from + 49))));
    onProgress?.(60 + Math.round((35 * Math.min(total, from + 49)) / Math.max(1, total)));
  }
  await writeJson(cache, keys.pages(doc.id), pages);
  await writeJson(cache, keys.doc(doc.id), doc);

  const entry: OfflineEntry = {
    id: doc.id,
    title: doc.title,
    pageCount: doc.pageCount ?? null,
    bytes: pdf.size,
    savedAt: new Date().toISOString(),
  };
  await writeJson(cache, INDEX, { user, docs: [...current, entry] } satisfies OfflineIndex);
  onProgress?.(100);
  return entry;
}

export async function removeOffline(id: string) {
  if (!offlineSupported()) return;
  const cache = await caches.open(CACHE);
  await Promise.all([cache.delete(keys.file(id)), cache.delete(keys.pages(id)), cache.delete(keys.doc(id))]);
  const index = await readIndex();
  if (index) await writeJson(cache, INDEX, { ...index, docs: index.docs.filter((d) => d.id !== id) });
}

/** Apaga tudo o que foi guardado (sair da conta, excluir a conta ou outra pessoa entrar no aparelho). */
export async function clearOffline() {
  if (offlineSupported()) await caches.delete(CACHE);
}

export async function offlinePdf(id: string): Promise<ArrayBuffer | null> {
  if (!offlineSupported()) return null;
  const response = await (await caches.open(CACHE)).match(keys.file(id));
  return response ? response.arrayBuffer() : null;
}

export async function offlinePages(id: string, from: number, to: number): Promise<DocumentPage[] | null> {
  const pages = await readJson<DocumentPage[]>(keys.pages(id));
  return pages ? pages.filter((p) => p.number >= from && p.number <= to) : null;
}

export async function offlineDocument(id: string): Promise<DocumentItem | null> {
  return readJson<DocumentItem>(keys.doc(id));
}

/** A requisição falhou por falta de conexão (ou servidor fora do ar), e não por uma resposta da API? */
export function isNetworkError(error: unknown) {
  return (
    error instanceof NetworkError ||
    error instanceof TypeError ||
    (error instanceof ApiError && (error.status === 502 || error.status === 504))
  );
}

/** Tenta a API; sem conexão, usa a cópia guardada no aparelho (se houver). */
export async function withOffline<T>(online: () => Promise<T>, offline: () => Promise<T | null>): Promise<T> {
  try {
    return await online();
  } catch (error) {
    if (!isNetworkError(error)) throw error;
    const saved = await offline().catch(() => null);
    if (saved === null) throw error;
    return saved;
  }
}
