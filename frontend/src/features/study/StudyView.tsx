import { useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Icon } from '../../components/Icon';
import { ProgressBar } from '../../components/ProgressBar';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import type { DocumentItem } from '../documents/api';
import { useAiStatus } from '../ai/hooks';
import * as study from './api';
import type { Flashcard, StudyGeneration, StudyGenerationKind } from './api';
import { isRunning, studyKeys, useDue, useFlashcards, useGenerations, useJobProgress, useQuizzes } from './hooks';
import { QuizRunner } from './QuizRunner';
import { ReviewSession } from './ReviewSession';
import styles from './Study.module.css';

type Part = 'flashcards' | 'quizzes';

/** Estudo do documento: flashcards com revisão espaçada e questionários com correção. */
export function StudyView({ doc, onOpenPage }: { doc: DocumentItem; onOpenPage: (page: number) => void }) {
  const [part, setPart] = useState<Part>('flashcards');
  return (
    <div className={styles.section}>
      <div className={styles.segmented} role="group" aria-label="Tipo de estudo">
        <button type="button" aria-pressed={part === 'flashcards'} onClick={() => setPart('flashcards')}>
          Flashcards
        </button>
        <button type="button" aria-pressed={part === 'quizzes'} onClick={() => setPart('quizzes')}>
          Questionários
        </button>
      </div>
      {part === 'flashcards' ? <FlashcardsPart doc={doc} onOpenPage={onOpenPage} /> : <QuizzesPart doc={doc} onOpenPage={onOpenPage} />}
    </div>
  );
}

function GenerateForm({ doc, kind }: { doc: DocumentItem; kind: StudyGenerationKind }) {
  const client = useQueryClient();
  const status = useAiStatus();
  const generations = useGenerations(doc.id);
  const [count, setCount] = useState(kind === 'Flashcards' ? 10 : 8);
  const [topic, setTopic] = useState('');
  const generate = useMutation({
    mutationFn: () => study.requestGeneration(doc.id, kind, count, topic.trim() || null),
    onSuccess: () => {
      setTopic('');
      void client.invalidateQueries({ queryKey: studyKeys.generations(doc.id) });
      void client.invalidateQueries({ queryKey: ['ai', 'status'] });
    },
  });
  const latest = generations.data?.find((g) => g.kind === kind);
  const busy = latest ? isRunning(latest.status) : false;
  const notConfigured = status.data && !status.data.configured;
  const what = kind === 'Flashcards' ? 'flashcards' : 'questões';

  return (
    <form
      className={styles.form}
      onSubmit={(e) => {
        e.preventDefault();
        generate.mutate();
      }}
    >
      <strong>{kind === 'Flashcards' ? 'Criar flashcards com IA' : 'Criar questionário com IA'}</strong>
      {notConfigured && <Alert tone="warning">{status.data?.reason ?? 'A IA não está configurada no servidor.'}</Alert>}
      {doc.status !== 'Ready' && <Alert tone="info">Disponível quando o processamento do documento terminar.</Alert>}
      <div className={styles.formRow}>
        <label>
          <span className={styles.small}>Quantidade</span>
          <select className={styles.select} value={count} onChange={(e) => setCount(Number(e.target.value))}>
            {[5, 8, 10, 15, 20, 30, 40].map((n) => (
              <option key={n} value={n}>
                {n} {what}
              </option>
            ))}
          </select>
        </label>
        <label style={{ flex: 2, minWidth: 200 }}>
          <span className={styles.small}>Assunto (opcional)</span>
          <input
            className={styles.input}
            value={topic}
            maxLength={300}
            placeholder="Em branco: o documento inteiro"
            onChange={(e) => setTopic(e.target.value)}
          />
        </label>
      </div>
      <Button
        type="submit"
        icon={<Icon name="sparkle" size={18} />}
        loading={generate.isPending}
        disabled={Boolean(notConfigured) || doc.status !== 'Ready' || busy}
      >
        Gerar {what}
      </Button>
      {generate.isError && <Alert tone="danger">{errorMessage(generate.error)}</Alert>}
      {latest && <GenerationStatus generation={latest} />}
    </form>
  );
}

function GenerationStatus({ generation }: { generation: StudyGeneration }) {
  const progress = useJobProgress(generation.id);
  if (isRunning(generation.status)) {
    return (
      <div role="status">
        <ProgressBar value={progress?.percent} label="Gerando" />
        <p className={styles.small}>{progress?.step ?? 'Lendo o documento. Pode levar alguns minutos; você pode continuar lendo.'}</p>
      </div>
    );
  }
  if (generation.status === 'Failed') return <Alert tone="danger">{generation.failureReason ?? 'A geração falhou.'}</Alert>;
  const when = new Date(generation.completedAt ?? generation.createdAt).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' });
  return (
    <p className={styles.small}>
      Última geração: {generation.created} {generation.kind === 'Flashcards' ? 'flashcards' : 'questões'} em {when}
      {generation.topic ? ` sobre "${generation.topic}"` : ''}.
    </p>
  );
}

function FlashcardsPart({ doc, onOpenPage }: { doc: DocumentItem; onOpenPage: (page: number) => void }) {
  const client = useQueryClient();
  const cards = useFlashcards(doc.id);
  const due = useDue(doc.id);
  const [reviewing, setReviewing] = useState(false);
  const [editing, setEditing] = useState<Flashcard | 'new' | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);
  const remove = useMutation({
    mutationFn: (id: string) => study.deleteFlashcard(doc.id, id),
    onSuccess: () => void client.invalidateQueries({ queryKey: studyKeys.all }),
  });

  if (reviewing && due.data) {
    return (
      <ReviewSession
        cards={due.data.cards.map((c) => ({ card: c.card }))}
        onOpenPage={(_doc, page) => onOpenPage(page)}
        onFinish={() => setReviewing(false)}
      />
    );
  }

  const dueCount = due.data?.dueCount ?? 0;
  return (
    <>
      <div className={styles.item}>
        <div className={styles.row}>
          <span>
            <strong>{dueCount}</strong> para revisar agora · {cards.data?.length ?? 0} no total
          </span>
          <Button disabled={dueCount === 0} onClick={() => setReviewing(true)}>
            Revisar
          </Button>
        </div>
        {dueCount === 0 && due.data?.nextDueAt && (
          <span className={styles.small}>
            Próxima revisão: {new Date(due.data.nextDueAt).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })}
          </span>
        )}
      </div>

      <GenerateForm doc={doc} kind="Flashcards" />

      <div className={styles.row}>
        <h3 className={styles.small}>Flashcards deste documento</h3>
        <Button variant="secondary" icon={<Icon name="plus" size={16} />} onClick={() => setEditing('new')}>
          Novo
        </Button>
      </div>
      {cards.isPending && <Spinner label="Carregando flashcards" />}
      {cards.data?.length === 0 && <p className={styles.muted}>Nenhum flashcard ainda. Gere com a IA ou crie o seu.</p>}
      <ul className={styles.list}>
        {cards.data?.map((card) => (
          <li key={card.id} className={styles.item}>
            <div className={styles.itemHead}>
              <button
                type="button"
                className={styles.itemButton}
                aria-expanded={openId === card.id}
                onClick={() => setOpenId(openId === card.id ? null : card.id)}
              >
                <strong>{card.front}</strong>
                {openId === card.id ? <span>{card.back}</span> : <span className={styles.small}>Toque para ver a resposta</span>}
              </button>
              <Button variant="ghost" aria-label="Editar flashcard" icon={<Icon name="edit" size={16} />} onClick={() => setEditing(card)}>
                <span className="sr-only">Editar</span>
              </Button>
              <Button
                variant="ghost"
                aria-label="Excluir flashcard"
                icon={<Icon name="trash" size={16} />}
                loading={remove.isPending && remove.variables === card.id}
                onClick={() => remove.mutate(card.id)}
              >
                <span className="sr-only">Excluir</span>
              </Button>
            </div>
            <div className={styles.exportRow}>
              {card.isDue ? (
                <span className={`${styles.badge} ${styles.badgeDue}`}>Para revisar</span>
              ) : (
                <span className={styles.badge}>Próxima: {new Date(card.dueAt).toLocaleDateString('pt-BR')}</span>
              )}
              {card.topic && <span className={styles.badge}>{card.topic}</span>}
              {card.source === 'Ai' && <span className={styles.badge}>IA</span>}
              {card.page != null && (
                <button type="button" className={styles.pageLink} onClick={() => onOpenPage(card.page!)}>
                  p. {card.page}
                </button>
              )}
            </div>
          </li>
        ))}
      </ul>
      {remove.isError && <Alert tone="danger">{errorMessage(remove.error)}</Alert>}
      {editing && <FlashcardDialog doc={doc} card={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

function FlashcardDialog({ doc, card, onClose }: { doc: DocumentItem; card: Flashcard | null; onClose: () => void }) {
  const client = useQueryClient();
  const [front, setFront] = useState(card?.front ?? '');
  const [back, setBack] = useState(card?.back ?? '');
  const [page, setPage] = useState(card?.page?.toString() ?? '');
  const [topic, setTopic] = useState(card?.topic ?? '');
  const save = useMutation({
    mutationFn: () => {
      const body = { front: front.trim(), back: back.trim(), page: page ? Number(page) : null, topic: topic.trim() || null };
      return card ? study.updateFlashcard(doc.id, card.id, body) : study.createFlashcard(doc.id, body);
    },
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: studyKeys.all });
      onClose();
    },
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (front.trim() && back.trim()) save.mutate();
  };
  return (
    <Dialog open onClose={onClose} title={card ? 'Editar flashcard' : 'Novo flashcard'}>
      <form className={styles.form} onSubmit={submit} style={{ border: 0, padding: 0 }}>
        <label>
          <span className={styles.small}>Pergunta</span>
          <textarea
            className={styles.textarea}
            value={front}
            maxLength={500}
            required
            autoFocus
            onChange={(e) => setFront(e.target.value)}
          />
        </label>
        <label>
          <span className={styles.small}>Resposta</span>
          <textarea className={styles.textarea} value={back} maxLength={2000} required onChange={(e) => setBack(e.target.value)} />
        </label>
        <div className={styles.formRow}>
          <label>
            <span className={styles.small}>Página (opcional)</span>
            <input
              className={styles.input}
              type="number"
              inputMode="numeric"
              min={1}
              max={doc.pageCount ?? undefined}
              value={page}
              onChange={(e) => setPage(e.target.value)}
            />
          </label>
          <label>
            <span className={styles.small}>Assunto (opcional)</span>
            <input className={styles.input} value={topic} maxLength={200} onChange={(e) => setTopic(e.target.value)} />
          </label>
        </div>
        {save.isError && <Alert tone="danger">{errorMessage(save.error)}</Alert>}
        <div className={styles.row}>
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button type="submit" loading={save.isPending} disabled={!front.trim() || !back.trim()}>
            Salvar
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function QuizzesPart({ doc, onOpenPage }: { doc: DocumentItem; onOpenPage: (page: number) => void }) {
  const client = useQueryClient();
  const quizzes = useQuizzes(doc.id);
  const generations = useGenerations(doc.id);
  const [openId, setOpenId] = useState<string | null>(null);
  const remove = useMutation({
    mutationFn: (id: string) => study.deleteQuiz(id),
    onSuccess: () => void client.invalidateQueries({ queryKey: studyKeys.quizzes(doc.id) }),
  });

  if (openId) return <QuizRunner quizId={openId} onOpenPage={onOpenPage} onClose={() => setOpenId(null)} />;

  // Abre direto o questionário que acabou de ficar pronto.
  const justCreated = generations.data?.find((g) => g.kind === 'Quiz' && g.status === 'Done' && g.quizId);

  return (
    <>
      <GenerateForm doc={doc} kind="Quiz" />
      <h3 className={styles.small}>Questionários deste documento</h3>
      {quizzes.isPending && <Spinner label="Carregando questionários" />}
      {quizzes.data?.length === 0 && <p className={styles.muted}>Nenhum questionário ainda.</p>}
      <ul className={styles.list}>
        {quizzes.data?.map((quiz) => (
          <li key={quiz.id} className={styles.item}>
            <div className={styles.itemHead}>
              <button type="button" className={styles.itemButton} onClick={() => setOpenId(quiz.id)}>
                <strong>{quiz.title}</strong>
                <span className={styles.small}>
                  {quiz.questionCount} questões
                  {quiz.attempts > 0
                    ? ` · ${quiz.attempts} ${quiz.attempts === 1 ? 'tentativa' : 'tentativas'} · melhor: ${quiz.bestCorrect} de ${quiz.questionCount}`
                    : ' · ainda não respondido'}
                  {justCreated?.quizId === quiz.id && quiz.attempts === 0 ? ' · novo' : ''}
                </span>
              </button>
              <Button
                variant="ghost"
                aria-label="Excluir questionário"
                icon={<Icon name="trash" size={16} />}
                loading={remove.isPending && remove.variables === quiz.id}
                onClick={() => remove.mutate(quiz.id)}
              >
                <span className="sr-only">Excluir</span>
              </Button>
            </div>
          </li>
        ))}
      </ul>
      <p className={styles.small}>
        Questões de múltipla escolha e verdadeiro ou falso, corrigidas na hora com explicação. Respostas abertas (dissertativas) ainda não
        são corrigidas pela plataforma.
      </p>
    </>
  );
}
