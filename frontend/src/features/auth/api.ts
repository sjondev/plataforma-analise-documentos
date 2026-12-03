import { api, resetCsrfToken } from '../../services/api/client';
import { ApiError } from '../../services/api/errors';
import type { components } from '../../services/api/schema';
import { isNetworkError, offlineUser } from '../offline/offlineStore';

export type CurrentUser = components['schemas']['CurrentUserResponse'];

/** Usuário logado, ou null quando não há sessão (401 não é erro aqui). */
export async function getCurrentUser(): Promise<CurrentUser | null> {
  try {
    const { data } = await api.GET('/api/v1/auth/me');
    return data ?? null;
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null;
    // Sem internet, mas com documentos guardados no aparelho: abre o app com a última conta, só para ler e ouvir.
    if (isNetworkError(error)) {
      const saved = await offlineUser().catch(() => null);
      if (saved) return saved;
    }
    throw error;
  }
}

export async function login(input: { email: string; password: string; rememberMe: boolean }) {
  const { data } = await api.POST('/api/v1/auth/login', { body: input });
  resetCsrfToken();
  return data!;
}

export async function register(input: { email: string; password: string; displayName: string }) {
  await api.POST('/api/v1/auth/register', { body: input });
}

export async function logout() {
  await api.POST('/api/v1/auth/logout');
  resetCsrfToken();
}

export async function confirmEmail(input: { userId: string; token: string }) {
  await api.POST('/api/v1/auth/confirm-email', { body: input });
}

export async function resendConfirmation(email: string) {
  await api.POST('/api/v1/auth/resend-confirmation', { body: { email } });
}

export async function forgotPassword(email: string) {
  await api.POST('/api/v1/auth/forgot-password', { body: { email } });
}

export async function resetPassword(input: { userId: string; token: string; newPassword: string }) {
  await api.POST('/api/v1/auth/reset-password', { body: input });
}

/** Exclui a conta e todos os dados (LGPD). Pede a senha de novo. */
export async function deleteAccount(password: string) {
  await api.DELETE('/api/v1/account', { body: { password } });
  resetCsrfToken();
}

/** Endereço do ZIP com todos os dados da pessoa (LGPD, acesso e portabilidade). */
export const exportDataUrl = '/api/v1/account/export';
