import createClient, { type Middleware } from 'openapi-fetch';
import type { paths } from './schema';
import { ApiError, NetworkError, type ProblemDetails } from './errors';

const UNSAFE_METHODS = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

let csrfToken: string | null = null;
let csrfRequest: Promise<string> | null = null;

/** Busca o token antiforgery (uma vez por vez, mesmo com várias chamadas simultâneas). */
async function fetchCsrfToken(): Promise<string> {
  csrfRequest ??= (async () => {
    try {
      const response = await fetch('/api/v1/auth/csrf', { credentials: 'same-origin', cache: 'no-store' });
      if (!response.ok) throw new ApiError(response.status, await readProblem(response));
      const body = (await response.json()) as { token: string };
      csrfToken = body.token;
      return body.token;
    } finally {
      csrfRequest = null;
    }
  })();
  return csrfRequest;
}

/** Token atual (busca se ainda não tiver). Usado pelo upload, que usa XMLHttpRequest para ter progresso. */
export async function getCsrfToken(): Promise<string> {
  return csrfToken ?? (await fetchCsrfToken());
}

/** O token muda quando a pessoa entra ou sai da conta: chame depois de login e logout. */
export function resetCsrfToken() {
  csrfToken = null;
}

export async function readProblem(response: Response): Promise<ProblemDetails> {
  try {
    return (await response.clone().json()) as ProblemDetails;
  } catch {
    return { status: response.status, title: response.statusText };
  }
}

const csrfMiddleware: Middleware = {
  async onRequest({ request }) {
    if (UNSAFE_METHODS.has(request.method)) {
      request.headers.set('X-XSRF-TOKEN', csrfToken ?? (await fetchCsrfToken()));
    }
    return request;
  },
};

const errorMiddleware: Middleware = {
  async onResponse({ response }) {
    if (!response.ok) {
      throw new ApiError(response.status, await readProblem(response));
    }
    return response;
  },
};

export const api = createClient<paths>({
  // Mesma origem do app (o nginx/Vite encaminha /api para a API).
  baseUrl: typeof window === 'undefined' ? '' : window.location.origin,
  credentials: 'same-origin',
  fetch: async (request) => {
    try {
      return await fetch(request);
    } catch {
      throw new NetworkError();
    }
  },
});

api.use(csrfMiddleware, errorMiddleware);
