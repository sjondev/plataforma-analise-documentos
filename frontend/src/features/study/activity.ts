import type { IconName } from '../../components/Icon';
import type { ActivityItem } from './api';

/** Para onde levar a pessoa ao tocar num item do histórico ("continuar de onde parei"). */
export function activityLink(item: ActivityItem): string | null {
  const doc = item.documentId;
  switch (item.kind) {
    case 'Reading':
      return doc ? `/documentos/${doc}${item.page ? `?pagina=${item.page}` : ''}` : null;
    case 'Analysis':
      return doc ? `/documentos/${doc}?assistente=1&aba=analises` : null;
    case 'Chat':
      return doc ? `/documentos/${doc}?assistente=1&aba=chat` : null;
    case 'FlashcardsCreated':
    case 'FlashcardsReviewed':
    case 'Quiz':
      return doc ? `/documentos/${doc}?assistente=1&aba=estudo` : null;
    case 'Highlights':
      return doc ? `/documentos/${doc}?painel=notas` : null;
    case 'Comparison':
      return item.targetId ? `/comparar?id=${item.targetId}` : null;
    default:
      return null;
  }
}

export const activityIcon: Record<ActivityItem['kind'], IconName> = {
  Reading: 'doc',
  Analysis: 'sparkle',
  Chat: 'sparkle',
  FlashcardsCreated: 'cards',
  FlashcardsReviewed: 'cards',
  Quiz: 'quiz',
  Comparison: 'compare',
  Highlights: 'highlight',
};

export function formatActivityWhen(at: string) {
  const date = new Date(at);
  const today = new Date();
  const yesterday = new Date();
  yesterday.setDate(today.getDate() - 1);
  const time = date.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
  if (date.toDateString() === today.toDateString()) return `hoje, ${time}`;
  if (date.toDateString() === yesterday.toDateString()) return `ontem, ${time}`;
  return date.toLocaleDateString('pt-BR', { day: '2-digit', month: 'short' }) + `, ${time}`;
}
