import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { getQuiz, submitQuiz, type QuizAttempt } from './api';
import { studyKeys } from './hooks';
import styles from './Study.module.css';

/** Responder um questionário. A correção (com a explicação de cada questão) vem da API depois do envio. */
export function QuizRunner({ quizId, onOpenPage, onClose }: { quizId: string; onOpenPage: (page: number) => void; onClose: () => void }) {
  const client = useQueryClient();
  const quiz = useQuery({ queryKey: studyKeys.quiz(quizId), queryFn: () => getQuiz(quizId) });
  const [answers, setAnswers] = useState<Record<number, number>>({});
  const [result, setResult] = useState<QuizAttempt | null>(null);

  const submit = useMutation({
    mutationFn: () =>
      submitQuiz(
        quizId,
        quiz.data!.questions.map((_, i) => answers[i] ?? null),
      ),
    onSuccess: (attempt) => {
      setResult(attempt);
      void client.invalidateQueries({ queryKey: studyKeys.quizzes(quiz.data!.documentId) });
    },
  });

  if (quiz.isPending) return <Spinner label="Carregando questionário" />;
  if (quiz.isError) return <Alert tone="danger">{errorMessage(quiz.error)}</Alert>;

  const questions = quiz.data.questions;
  const answered = Object.keys(answers).length;

  if (result) {
    return (
      <div className={styles.section}>
        <div className={styles.row}>
          <h3>{quiz.data.title}</h3>
          <Button variant="ghost" onClick={onClose}>
            Fechar
          </Button>
        </div>
        <p role="status">
          <span className={styles.score}>
            {result.correct} de {result.total}
          </span>{' '}
          ({result.percent}% de acertos)
        </p>
        {result.questions.map((q) => (
          <fieldset key={q.questionId} className={styles.question}>
            <legend>
              {q.ordinal}. {q.prompt}
            </legend>
            <span className={`${styles.badge} ${q.isCorrect ? styles.badgeOk : styles.badgeBad}`}>
              {q.isCorrect ? 'Acertou' : q.chosen == null ? 'Em branco' : 'Errou'}
            </span>
            {q.options.map((option, i) => (
              <div
                key={i}
                className={`${styles.option} ${i === q.correctOption ? styles.optionCorrect : ''} ${i === q.chosen && !q.isCorrect ? styles.optionWrong : ''}`}
              >
                <span>
                  {option}
                  {i === q.correctOption ? ' (correta)' : ''}
                  {i === q.chosen ? ' · sua resposta' : ''}
                </span>
              </div>
            ))}
            <p className={styles.explanation}>{q.explanation}</p>
            {q.page != null && (
              <button type="button" className={styles.pageLink} onClick={() => onOpenPage(q.page!)}>
                Ver no PDF, p. {q.page}
              </button>
            )}
          </fieldset>
        ))}
        <Button
          variant="secondary"
          onClick={() => {
            setResult(null);
            setAnswers({});
          }}
        >
          Refazer
        </Button>
      </div>
    );
  }

  return (
    <form
      className={styles.section}
      onSubmit={(e) => {
        e.preventDefault();
        submit.mutate();
      }}
    >
      <div className={styles.row}>
        <h3>{quiz.data.title}</h3>
        <Button type="button" variant="ghost" onClick={onClose}>
          Fechar
        </Button>
      </div>
      {questions.map((q, qi) => (
        <fieldset key={q.id} className={styles.question}>
          <legend>
            {q.ordinal}. {q.prompt}
          </legend>
          {q.options.map((option, oi) => (
            <label key={oi} className={styles.option}>
              <input
                type="radio"
                name={`q-${q.id}`}
                checked={answers[qi] === oi}
                onChange={() => setAnswers((a) => ({ ...a, [qi]: oi }))}
              />
              <span>{option}</span>
            </label>
          ))}
        </fieldset>
      ))}
      {submit.isError && <Alert tone="danger">{errorMessage(submit.error)}</Alert>}
      <p className={styles.small}>
        {answered} de {questions.length} respondidas. Questões em branco contam como erro.
      </p>
      <Button type="submit" loading={submit.isPending}>
        Corrigir
      </Button>
      <p className={styles.small}>
        Gerado por {quiz.data.model} · prompt {quiz.data.promptVersion}. A correção explica cada resposta com a página do documento.
      </p>
    </form>
  );
}
