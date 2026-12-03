import { createContext, useContext } from 'react';
import type { DocumentItem } from '../documents/api';
import { speechSupported } from './speech';

export interface QuickListenValue {
  /** Documento tocando agora na biblioteca (ou null). */
  current: DocumentItem | null;
  /** Começa a ouvir um documento sem abrir o leitor (de onde a pessoa parou). Chamar direto do toque. */
  start: (doc: DocumentItem) => void;
}

export const QuickListenContext = createContext<QuickListenValue | null>(null);

/** O "Ouvir" da biblioteca. Fora dele (ex.: tela inicial), o botão de play não aparece. */
export function useQuickListen() {
  return useContext(QuickListenContext);
}

/** Dá para ouvir quando o documento está pronto e tem páginas. */
export function canQuickListen(doc: DocumentItem) {
  return speechSupported() && doc.status === 'Ready' && (doc.pageCount ?? 0) > 0;
}
