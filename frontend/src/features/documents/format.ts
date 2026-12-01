import type { DocumentItem } from './api';

const bytes = new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 1 });

export function formatBytes(size: number) {
  if (size < 1024) return `${size} B`;
  if (size < 1024 * 1024) return `${bytes.format(size / 1024)} KB`;
  return `${bytes.format(size / (1024 * 1024))} MB`;
}

const relative = new Intl.RelativeTimeFormat('pt-BR', { numeric: 'auto' });
const dateFormat = new Intl.DateTimeFormat('pt-BR', { day: 'numeric', month: 'short', year: 'numeric' });

/** "agora", "há 5 minutos", "ontem", ou a data para coisas antigas. */
export function formatWhen(iso: string, now = Date.now()) {
  const date = new Date(iso);
  const seconds = Math.round((date.getTime() - now) / 1000);
  const abs = Math.abs(seconds);
  if (abs < 45) return 'agora';
  if (abs < 3600) return relative.format(Math.round(seconds / 60), 'minute');
  if (abs < 86_400) return relative.format(Math.round(seconds / 3600), 'hour');
  if (abs < 7 * 86_400) return relative.format(Math.round(seconds / 86_400), 'day');
  return dateFormat.format(date);
}

export function pagesLabel(count: number | null | undefined) {
  if (!count) return null;
  return count === 1 ? '1 página' : `${count} páginas`;
}

export type StatusTone = 'neutral' | 'progress' | 'success' | 'danger';

export function statusInfo(doc: Pick<DocumentItem, 'status' | 'stage' | 'progressPercent'>): { label: string; tone: StatusTone } {
  switch (doc.status) {
    case 'Ready':
      return { label: 'Pronto', tone: 'success' };
    case 'Failed':
      return { label: 'Falhou', tone: 'danger' };
    case 'Processing':
      return {
        label:
          doc.stage === 'Opening'
            ? 'Abrindo o PDF…'
            : doc.stage === 'Finishing'
              ? 'Finalizando…'
              : `Lendo páginas… ${doc.progressPercent}%`,
        tone: 'progress',
      };
    default:
      return { label: 'Na fila', tone: 'progress' };
  }
}

export const isWorking = (doc: Pick<DocumentItem, 'status'>) => doc.status !== 'Ready' && doc.status !== 'Failed';
