import { useState } from 'react';
import type { DocumentItem } from '../documents/api';
import { AnalysisView } from './AnalysisView';
import { ChatView } from './ChatView';
import { CoverageView } from './CoverageView';
import { useInsightsRealtime } from './hooks';
import { StudyView } from '../study/StudyView';
import styles from './Assistant.module.css';

export type AssistantTab = 'chat' | 'analyses' | 'study' | 'coverage';

const TABS: { id: AssistantTab; label: string }[] = [
  { id: 'chat', label: 'Chat' },
  { id: 'analyses', label: 'Análises' },
  { id: 'study', label: 'Estudo' },
  { id: 'coverage', label: 'Cobertura' },
];

/** Assistente do documento: chat com referências, modos de análise, estudo (flashcards e questionários) e cobertura. */
export function AssistantPanel({
  doc,
  onOpenPage,
  initialTab = 'chat',
}: {
  doc: DocumentItem;
  onOpenPage: (page: number) => void;
  initialTab?: AssistantTab;
}) {
  const [tab, setTab] = useState<AssistantTab>(initialTab);
  useInsightsRealtime(doc.id);

  return (
    <div className={styles.assistant}>
      <div className={styles.tabs} role="tablist" aria-label="Assistente">
        {TABS.map((t) => (
          <button
            key={t.id}
            type="button"
            role="tab"
            id={`assistant-tab-${t.id}`}
            aria-controls="assistant-content"
            aria-selected={tab === t.id}
            className={styles.tab}
            onClick={() => setTab(t.id)}
          >
            {t.label}
          </button>
        ))}
      </div>
      <div id="assistant-content" role="tabpanel" aria-labelledby={`assistant-tab-${tab}`} className={styles.content}>
        {tab === 'chat' && <ChatView doc={doc} onOpenPage={onOpenPage} />}
        {tab === 'analyses' && <AnalysisView doc={doc} onOpenPage={onOpenPage} />}
        {tab === 'study' && <StudyView doc={doc} onOpenPage={onOpenPage} />}
        {tab === 'coverage' && <CoverageView doc={doc} onOpenPage={onOpenPage} />}
      </div>
    </div>
  );
}
