import { useState } from 'react';
import { useInfiniteQuery } from '@tanstack/react-query';
import { Alert } from '../components/Alert';
import { Button } from '../components/Button';
import { Card } from '../components/Card';
import { EmptyState } from '../components/EmptyState';
import { Icon } from '../components/Icon';
import { Spinner } from '../components/Spinner';
import { ActivityList } from '../features/study/ActivityList';
import { getHistory } from '../features/study/api';
import { studyKeys, useDue } from '../features/study/hooks';
import { ReviewSession } from '../features/study/ReviewSession';
import { ReviewStatsCard } from '../features/study/ReviewStatsCard';
import { errorMessage } from '../services/api/errors';
import styles from './StudyPage.module.css';

/** Estudar: revisão dos flashcards vencidos de todos os documentos e histórico de estudo e análise. */
export function StudyPage() {
  const due = useDue();
  const [reviewing, setReviewing] = useState(false);
  const history = useInfiniteQuery({
    queryKey: studyKeys.history,
    queryFn: ({ pageParam }) => getHistory(pageParam ?? undefined),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextBefore ?? undefined,
  });
  const items = history.data?.pages.flatMap((p) => p.items) ?? [];
  const dueCount = due.data?.dueCount ?? 0;

  return (
    <div className={styles.page}>
      <header>
        <h1>Estudar</h1>
        <p className={styles.subtitle}>Revise os flashcards no dia certo e volte ao que estava fazendo.</p>
      </header>

      {reviewing && due.data ? (
        <ReviewSession
          cards={due.data.cards.map((c) => ({ card: c.card, documentTitle: c.documentTitle }))}
          onFinish={() => {
            setReviewing(false);
            void due.refetch();
          }}
        />
      ) : (
        <Card>
          <div className={styles.review}>
            <span className={styles.reviewIcon} aria-hidden="true">
              <Icon name="cards" size={24} />
            </span>
            <div className={styles.reviewText}>
              {due.isPending ? (
                <Spinner label="Carregando flashcards" />
              ) : due.isError ? (
                <Alert tone="danger">{errorMessage(due.error)}</Alert>
              ) : (
                <>
                  <strong>
                    {dueCount === 0
                      ? 'Nenhum flashcard para revisar agora'
                      : `${dueCount} ${dueCount === 1 ? 'flashcard' : 'flashcards'} para revisar`}
                  </strong>
                  <span>
                    {due.data.totalCount === 0
                      ? 'Crie flashcards num documento: Assistente › Estudo.'
                      : dueCount === 0 && due.data.nextDueAt
                        ? `Próxima revisão: ${new Date(due.data.nextDueAt).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })}`
                        : `${due.data.totalCount} no total`}
                  </span>
                </>
              )}
            </div>
            <Button disabled={dueCount === 0} onClick={() => setReviewing(true)}>
              Revisar agora
            </Button>
          </div>
        </Card>
      )}

      <section aria-labelledby="desempenho" className={styles.section}>
        <h2 id="desempenho">Desempenho nos últimos 30 dias</h2>
        <ReviewStatsCard />
      </section>

      <section aria-labelledby="historico" className={styles.section}>
        <h2 id="historico">Histórico</h2>
        {history.isPending && <Spinner label="Carregando histórico" />}
        {history.isError && <Alert tone="danger">{errorMessage(history.error)}</Alert>}
        {history.isSuccess && items.length === 0 && (
          <EmptyState icon={<Icon name="clock" size={26} />} title="Nada por aqui ainda">
            Leituras, análises, conversas, flashcards, questionários e comparações aparecem aqui.
          </EmptyState>
        )}
        {items.length > 0 && (
          <Card>
            <ActivityList items={items} />
          </Card>
        )}
        {history.hasNextPage && (
          <Button variant="secondary" loading={history.isFetchingNextPage} onClick={() => void history.fetchNextPage()}>
            Carregar mais
          </Button>
        )}
      </section>
    </div>
  );
}
