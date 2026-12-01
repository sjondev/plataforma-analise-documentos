/** Erro da API no formato Problem Details (RFC 9457), já com mensagens em português. */
export interface ProblemDetails {
  status?: number;
  title?: string;
  detail?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails) {
    super(problem.detail ?? problem.title ?? 'Algo deu errado.');
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
  }

  /** Erros por campo, com o nome do campo como a API envia (camelCase). */
  get fieldErrors(): Record<string, string> {
    const result: Record<string, string> = {};
    for (const [field, messages] of Object.entries(this.problem.errors ?? {})) {
      if (messages[0]) result[field] = messages[0];
    }
    return result;
  }
}

export class NetworkError extends Error {
  constructor() {
    super('Sem conexão com o servidor. Verifique sua internet e tente de novo.');
    this.name = 'NetworkError';
  }
}

/** Mensagem curta para mostrar ao usuário, qualquer que seja o erro. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError || error instanceof NetworkError) return error.message;
  return 'Algo deu errado. Tente de novo.';
}
