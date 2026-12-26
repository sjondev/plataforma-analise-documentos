import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { errorMessage } from '../../services/api/errors';
import { reviewFlashcard, type Flashcard, type ReviewGrade } from './api';
import { studyKeys } from './hooks';
import styles from './Study.module.css';

export interface ReviewCard {
  card: Flashcard;
  documentTitle?: string | null;
}

const GRADES: { grade: ReviewGrade; label: string; hint: string; variant: 'danger' | 'secondary' | 'primary' }[] = [
  { grade: 'Again', label: 'Errei', hint: 'volta em 10 minutos', variant: 'danger' },
  { grade: 'Hard', label: 'Difícil', hint: 'intervalo curto', variant: 'secondary' },
  { grade: 'Good', label: 'Bom', hint: 'intervalo normal', variant: 'secondary' },
  { grade: 'Easy', label: 'Fácil', hint: 'intervalo maior', variant: 'primary' },
];

/**
 * Revisão espaçada: mostra a pergunta, a pessoa tenta lembrar, vê a resposta e diz como foi.
 * A próxima data de cada cartão é calculada na API (SM-2).
 */
export function ReviewSession({
  cards,
  onOpenPage,
  onFinish,
}: {
  cards: ReviewCard[];
  onOpenPage?: (documentId: string, page: number) => void;
  onFinish: () => void;
}) {
  const client = useQueryClient();
  const [queue] = useState(cards);
  const [index, setIndex] = useState(0);
  const [showBack, setShowBack] = useState(false);
  const [results, setResults] = useState<Record<ReviewGrade, number>>({ Again: 0, Hard: 0, Good: 0, Easy: 0 });

  const review = useMutation({
    mutationFn: (grade: ReviewGrade) => reviewFlashcard(queue[index].card.id, grade),
    onSuccess: (_card, grade) => {
      setResults((r) => ({ ...r, [grade]: r[grade] + 1 }));
      setShowBack(false);
      setIndex((i) => i + 1);
      void client.invalidateQueries({ queryKey: studyKeys.all });
    },
  });

  if (index >= queue.length) {
    return (
      <div className={styles.card} role="status">
        <p className={styles.cardFront}>Revisão concluída</p>
        <p>
          Você revisou {queue.length} {queue.length === 1 ? 'cartão' : 'cartões'}: {results.Easy + results.Good} bem, {results.Hard} com
          dificuldade e {results.Again} para rever.
        </p>
        <Button onClick={onFinish}>Voltar</Button>
      </div>
    );
  }

  const current = queue[index];
  const page = current.card.page;
  return (
    <div className={styles.card} aria-live="polite">
      <div className={styles.row}>
        <span className={styles.small}>
          Cartão {index + 1} de {queue.length}
          {current.documentTitle ? ` · ${current.documentTitle}` : ''}
          {current.card.topic ? ` · ${current.card.topic}` : ''}
        </span>
        <Button variant="ghost" onClick={onFinish}>
          Encerrar
        </Button>
      </div>
      <p className={styles.cardFront}>{current.card.front}</p>
      {showBack ? (
        <>
          <div className={styles.cardBack}>{current.card.back}</div>
          {page != null &&
            (onOpenPage ? (
              <button type="button" className={styles.pageLink} onClick={() => onOpenPage(current.card.documentId, page)}>
                Ver no PDF, p. {page}
              </button>
            ) : (
              <Link className={styles.pageLink} to={`/documentos/${current.card.documentId}?pagina=${page}`}>
                Ver no PDF, p. {page}
              </Link>
            ))}
          <p className={styles.small}>Como foi lembrar a resposta?</p>
          <div className={styles.grades} role="group" aria-label="Como foi">
            {GRADES.map((g) => (
              <Button
                key={g.grade}
                variant={g.variant}
                title={g.hint}
                loading={review.isPending && review.variables === g.grade}
                disabled={review.isPending}
                onClick={() => review.mutate(g.grade)}
              >
                {g.label}
              </Button>
            ))}
          </div>
          {review.isError && <Alert tone="danger">{errorMessage(review.error)}</Alert>}
        </>
      ) : (
        <Button onClick={() => setShowBack(true)}>Mostrar resposta</Button>
      )}
    </div>
  );
}
