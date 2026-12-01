import { useSyncExternalStore } from 'react';
import { getCsrfToken, resetCsrfToken } from '../../services/api/client';
import type { ProblemDetails } from '../../services/api/errors';
import type { DocumentItem } from './api';

/** Mesmo limite padrão da API (Documents:MaxFileSizeBytes). A API confere de novo. */
export const MAX_FILE_BYTES = 100 * 1024 * 1024;

export type UploadState =
  | { kind: 'uploading'; percent: number }
  | { kind: 'scanning' }
  | { kind: 'done'; document: DocumentItem }
  | { kind: 'duplicate'; existingId: string; message: string }
  | { kind: 'error'; message: string }
  | { kind: 'canceled' };

export interface UploadItem {
  id: string;
  file: File;
  folderId: string | null;
  state: UploadState;
}

class UploadFailed extends Error {
  constructor(
    readonly status: number,
    readonly problem: ProblemDetails & { code?: string; existingDocumentId?: string },
  ) {
    super(problem.detail ?? problem.title ?? 'Não foi possível enviar.');
  }
}

/**
 * Envia com XMLHttpRequest porque o fetch ainda não informa o progresso do envio (principalmente no Safari).
 * Mesma origem, cookie de sessão e cabeçalho CSRF, igual às outras chamadas.
 */
function send(
  file: File,
  options: { folderId: string | null; allowDuplicate: boolean; token: string; onProgress: (sent: number) => void; signal: AbortSignal },
) {
  return new Promise<DocumentItem>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', `/api/v1/documents${options.allowDuplicate ? '?allowDuplicate=true' : ''}`);
    xhr.withCredentials = true;
    xhr.setRequestHeader('X-XSRF-TOKEN', options.token);
    xhr.responseType = 'json';
    xhr.upload.onprogress = (e) => e.lengthComputable && options.onProgress(e.loaded / e.total);
    xhr.onload = () => {
      if (xhr.status === 201) resolve(xhr.response as DocumentItem);
      else reject(new UploadFailed(xhr.status, (xhr.response as ProblemDetails | null) ?? { title: xhr.statusText }));
    };
    xhr.onerror = () => reject(new UploadFailed(0, { detail: 'Sem conexão com o servidor. Verifique sua internet e tente de novo.' }));
    xhr.onabort = () => reject(new DOMException('cancelado', 'AbortError'));
    options.signal.addEventListener('abort', () => xhr.abort(), { once: true });

    const form = new FormData();
    form.append('file', file, file.name);
    if (options.folderId) form.append('folderId', options.folderId);
    xhr.send(form);
  });
}

type Listener = () => void;

/** Fila de envios do app. Fica fora dos componentes para o envio continuar ao trocar de tela. */
class UploadQueue {
  private items: UploadItem[] = [];
  private controllers = new Map<string, AbortController>();
  private listeners = new Set<Listener>();
  private onUploaded: ((doc: DocumentItem) => void) | null = null;

  subscribe = (listener: Listener) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  snapshot = () => this.items;

  /** Chamado quando um documento termina de subir (atualiza a biblioteca). */
  setOnUploaded(callback: ((doc: DocumentItem) => void) | null) {
    this.onUploaded = callback;
  }

  add(files: Iterable<File>, folderId: string | null) {
    for (const file of files) {
      const id = crypto.randomUUID();
      const problem = validate(file);
      this.items = [
        { id, file, folderId, state: problem ? { kind: 'error', message: problem } : { kind: 'uploading', percent: 0 } },
        ...this.items,
      ];
      this.emit();
      if (!problem) void this.start(id, false);
    }
  }

  /** "Enviar mesmo assim" depois do aviso de duplicado, ou "Tentar de novo" depois de erro. */
  retry(id: string, allowDuplicate: boolean) {
    this.update(id, { kind: 'uploading', percent: 0 });
    void this.start(id, allowDuplicate);
  }

  cancel(id: string) {
    this.controllers.get(id)?.abort();
  }

  dismiss(id: string) {
    this.cancel(id);
    this.items = this.items.filter((item) => item.id !== id);
    this.emit();
  }

  clearFinished() {
    this.items = this.items.filter((item) => item.state.kind === 'uploading' || item.state.kind === 'scanning');
    this.emit();
  }

  private async start(id: string, allowDuplicate: boolean) {
    const item = this.items.find((i) => i.id === id);
    if (!item) return;
    const controller = new AbortController();
    this.controllers.set(id, controller);
    try {
      const token = await getCsrfToken();
      const document = await send(item.file, {
        folderId: item.folderId,
        allowDuplicate,
        token,
        signal: controller.signal,
        onProgress: (fraction) =>
          // Depois de 100% enviado, o servidor ainda passa o antivírus: mostramos "Verificando…".
          this.update(id, fraction >= 1 ? { kind: 'scanning' } : { kind: 'uploading', percent: Math.round(fraction * 100) }),
      });
      this.update(id, { kind: 'done', document });
      this.onUploaded?.(document);
    } catch (error) {
      if (error instanceof DOMException && error.name === 'AbortError') {
        this.update(id, { kind: 'canceled' });
      } else if (
        error instanceof UploadFailed &&
        error.status === 409 &&
        error.problem.code === 'duplicate' &&
        error.problem.existingDocumentId
      ) {
        this.update(id, { kind: 'duplicate', existingId: error.problem.existingDocumentId, message: error.message });
      } else {
        if (error instanceof UploadFailed && error.status === 400) resetCsrfToken();
        this.update(id, { kind: 'error', message: error instanceof Error ? error.message : 'Não foi possível enviar.' });
      }
    } finally {
      this.controllers.delete(id);
    }
  }

  private update(id: string, state: UploadState) {
    this.items = this.items.map((item) => (item.id === id ? { ...item, state } : item));
    this.emit();
  }

  private emit() {
    for (const listener of this.listeners) listener();
  }
}

export function validate(file: File): string | null {
  const looksPdf = file.type === 'application/pdf' || file.name.toLowerCase().endsWith('.pdf');
  if (!looksPdf) return 'Escolha um arquivo PDF.';
  if (file.size === 0) return 'O arquivo está vazio.';
  if (file.size > MAX_FILE_BYTES) return `O arquivo passa do limite de ${MAX_FILE_BYTES / (1024 * 1024)} MB.`;
  return null;
}

export const uploads = new UploadQueue();

export function useUploads() {
  return useSyncExternalStore(uploads.subscribe, uploads.snapshot);
}
