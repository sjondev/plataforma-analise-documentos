import { api } from '../../services/api/client';
import { ApiError } from '../../services/api/errors';
import type { components } from '../../services/api/schema';
import { isNetworkError } from '../offline/offlineStore';

export type ConfidentialTerm = components['schemas']['ConfidentialTermResponse'];

const LOCAL_KEY = 'sigiloso.termo';

interface LocalAcceptance {
  userId: string;
  term: ConfidentialTerm;
}

/**
 * Termo do modo sigiloso e o último aceite. O aceite fica gravado na conta; uma cópia fica neste navegador para o
 * modo sigiloso abrir sem internet (só se a última versão vista já estava aceita por esta conta).
 */
export async function getConfidentialTerm(userId: string): Promise<ConfidentialTerm> {
  try {
    const { data } = await api.GET('/api/v1/account/terms/confidential-mode');
    remember(userId, data!);
    return data!;
  } catch (error) {
    if (isNetworkError(error)) {
      const saved = readLocal();
      if (saved && saved.userId === userId) return saved.term;
    }
    throw error;
  }
}

export async function acceptConfidentialTerm(userId: string, version: number): Promise<ConfidentialTerm> {
  const { data } = await api.POST('/api/v1/account/terms/confidential-mode/acceptances', { body: { version } });
  remember(userId, data!);
  return data!;
}

/** O termo mudou entre mostrar e aceitar (409): é preciso mostrar o texto novo. */
export const isTermChanged = (error: unknown) => error instanceof ApiError && error.status === 409;

function remember(userId: string, term: ConfidentialTerm) {
  localStorage.setItem(LOCAL_KEY, JSON.stringify({ userId, term } satisfies LocalAcceptance));
}

function readLocal(): LocalAcceptance | null {
  try {
    return JSON.parse(localStorage.getItem(LOCAL_KEY) ?? 'null') as LocalAcceptance | null;
  } catch {
    return null;
  }
}

/** Apaga a cópia local do aceite (ao sair da conta). */
export function forgetConfidentialTerm() {
  localStorage.removeItem(LOCAL_KEY);
}
