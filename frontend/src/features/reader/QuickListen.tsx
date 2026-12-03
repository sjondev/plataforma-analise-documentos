import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { DocumentItem } from '../documents/api';
import { QuickListenContext } from './quickListenContext';
import { getProgress, saveProgress } from '../documents/api';
import { ListenBar } from './ListenBar';
import { useListening } from './useListening';
import styles from './QuickListen.module.css';

/**
 * Ouvir direto da biblioteca: o play de cada PDF lê o texto em voz alta sem abrir o documento, continuando da página
 * e da frase onde a pessoa parou (e salvando a posição, como no leitor). A barra fica presa embaixo da lista.
 */
export function QuickListenProvider({ children }: { children: ReactNode }) {
  const [current, setCurrent] = useState<DocumentItem | null>(null);

  const start = useCallback((doc: DocumentItem) => {
    // O iPhone só libera a voz dentro do toque; a leitura começa depois de buscar onde a pessoa parou.
    window.speechSynthesis.cancel();
    window.speechSynthesis.speak(new SpeechSynthesisUtterance(''));
    setCurrent(doc);
  }, []);

  return (
    <QuickListenContext.Provider value={{ current, start }}>
      {children}
      {current && <QuickListenBar key={current.id} doc={current} onClose={() => setCurrent(null)} />}
    </QuickListenContext.Provider>
  );
}

function QuickListenBar({ doc, onClose }: { doc: DocumentItem; onClose: () => void }) {
  const onPosition = useCallback(
    (p: { page: number; sentence: number }) => void saveProgress(doc.id, p.page, p.sentence).catch(() => undefined),
    [doc.id],
  );
  const listening = useListening(doc.id, doc.pageCount ?? 0, onPosition);
  const { play, stop } = listening;
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    void getProgress(doc.id)
      .then((p) => play({ page: p.currentPage, sentence: p.listeningSentence ?? 0 }))
      .catch(() => play({ page: 1, sentence: 0 }));
  }, [doc.id, play]);

  return (
    <aside className={styles.dock} aria-label={`Ouvindo ${doc.title}`}>
      <div className={styles.head}>
        <span className={styles.title}>{doc.title}</span>
        <Link to={`/documentos/${doc.id}`} className={styles.open} onClick={stop}>
          Abrir
        </Link>
      </div>
      <ListenBar
        listening={listening}
        onClose={() => {
          stop();
          onClose();
        }}
      />
    </aside>
  );
}
