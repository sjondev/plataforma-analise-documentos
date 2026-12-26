import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';
import { mergeLines } from '../reader/selection';
import { RichText } from '../ai/RichText';
import { QuizRunner } from './QuizRunner';
import { ReviewSession } from './ReviewSession';
import { ReviewStatsCard } from './ReviewStatsCard';
import type { Flashcard } from './api';

const reviewed: string[] = [];
let submitted: (number | null)[] | null = null;

vi.mock('./api', async (original) => ({
  ...(await original<typeof import('./api')>()),
  reviewStats: async () => ({
    days: 30,
    totalReviews: 12,
    remembered: 9,
    rememberedPercent: 75,
    cardsReviewed: 5,
    streakDays: 3,
    byGrade: { Again: 3, Hard: 2, Good: 5, Easy: 2 },
    perDay: [],
  }),
  reviewFlashcard: async (id: string, grade: string) => {
    reviewed.push(`${id}:${grade}`);
    return {};
  },
  getQuiz: async () => ({
    id: 'q1',
    documentId: 'd1',
    title: 'Questionário: receita',
    topic: null,
    model: 'claude-opus-5-5',
    promptVersion: 'quiz@1',
    createdAt: '2026-12-02T12:00:00Z',
    questions: [
      { id: 'a', ordinal: 1, kind: 'MultipleChoice', prompt: 'Qual região vendeu mais?', options: ['Norte', 'Sul'] },
      { id: 'b', ordinal: 2, kind: 'TrueFalse', prompt: 'A meta é expandir no Norte.', options: ['Verdadeiro', 'Falso'] },
    ],
  }),
  submitQuiz: async (_id: string, answers: (number | null)[]) => {
    submitted = answers;
    return {
      id: 't1',
      quizId: 'q1',
      correct: 1,
      total: 2,
      percent: 50,
      completedAt: '2026-12-02T12:01:00Z',
      questions: [
        {
          questionId: 'a',
          ordinal: 1,
          prompt: 'Qual região vendeu mais?',
          options: ['Norte', 'Sul'],
          chosen: 1,
          correctOption: 1,
          isCorrect: true,
          explanation: 'O Sul teve R$ 120 mil [p. 2].',
          page: 2,
        },
        {
          questionId: 'b',
          ordinal: 2,
          prompt: 'A meta é expandir no Norte.',
          options: ['Verdadeiro', 'Falso'],
          chosen: null,
          correctOption: 0,
          isCorrect: false,
          explanation: 'Está nas metas.',
          page: 1,
        },
      ],
    };
  },
}));

function wrap(children: ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return (
    <QueryClientProvider client={client}>
      <MemoryRouter>{children}</MemoryRouter>
    </QueryClientProvider>
  );
}

const card = (id: string, front: string, back: string, page: number | null = 3): Flashcard => ({
  id,
  documentId: 'd1',
  front,
  back,
  page,
  topic: 'Receita',
  source: 'Ai',
  repetitions: 0,
  intervalDays: 0,
  dueAt: '2026-12-02T12:00:00Z',
  lastReviewedAt: null,
  reviewCount: 0,
  lapseCount: 0,
  isDue: true,
  createdAt: '2026-12-02T12:00:00Z',
});

describe('Revisão de flashcards', () => {
  it('mostra a resposta só quando pedido, registra a nota e resume no fim', async () => {
    const user = userEvent.setup();
    const onOpenPage = vi.fn();
    render(
      wrap(
        <ReviewSession
          cards={[{ card: card('c1', 'Quem vendeu mais?', 'O Sul.') }, { card: card('c2', 'Qual a meta?', 'Expandir.', null) }]}
          onOpenPage={onOpenPage}
          onFinish={() => {}}
        />,
      ),
    );
    expect(screen.getByText('Quem vendeu mais?')).toBeInTheDocument();
    expect(screen.queryByText('O Sul.')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Mostrar resposta' }));
    expect(screen.getByText('O Sul.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ver no PDF, p. 3' }));
    expect(onOpenPage).toHaveBeenCalledWith('d1', 3);
    await user.click(screen.getByRole('button', { name: 'Bom' }));
    expect(await screen.findByText('Qual a meta?')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Mostrar resposta' }));
    await user.click(screen.getByRole('button', { name: 'Errei' }));
    expect(await screen.findByText('Revisão concluída')).toBeInTheDocument();
    expect(screen.getByText(/1 bem, 0 com dificuldade e 1 para rever/)).toBeInTheDocument();
    expect(reviewed).toEqual(['c1:Good', 'c2:Again']);
  });
});

describe('Questionário', () => {
  it('não mostra respostas antes de enviar e depois mostra a correção com explicação e página', async () => {
    const user = userEvent.setup();
    const onOpenPage = vi.fn();
    render(wrap(<QuizRunner quizId="q1" onOpenPage={onOpenPage} onClose={() => {}} />));
    expect(await screen.findByText('1. Qual região vendeu mais?')).toBeInTheDocument();
    expect(screen.queryByText(/correta/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('radio', { name: 'Sul' }));
    expect(screen.getByText('1 de 2 respondidas. Questões em branco contam como erro.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Corrigir' }));
    expect(await screen.findByText('1 de 2')).toBeInTheDocument();
    expect(submitted).toEqual([1, null]);
    expect(screen.getByText('Acertou')).toBeInTheDocument();
    expect(screen.getByText('Em branco')).toBeInTheDocument();
    expect(screen.getByText('O Sul teve R$ 120 mil [p. 2].')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ver no PDF, p. 2' }));
    expect(onOpenPage).toHaveBeenCalledWith(2);
  });
});

describe('Destaques', () => {
  it('junta os pedaços da mesma linha e mantém linhas diferentes separadas', () => {
    const merged = mergeLines([
      { x: 0.1, y: 0.2, w: 0.1, h: 0.02 },
      { x: 0.205, y: 0.2005, w: 0.2, h: 0.02 },
      { x: 0.1, y: 0.23, w: 0.3, h: 0.02 },
    ]);
    expect(merged).toHaveLength(2);
    expect(merged[0]!.x).toBe(0.1);
    expect(merged[0]!.w).toBeCloseTo(0.305, 3);
  });
});

describe('Referências de comparação', () => {
  it('transforma [D2 p. 5] em botão que abre o documento 2 na página 5', async () => {
    const user = userEvent.setup();
    const onDocPage = vi.fn();
    render(<RichText text="Prazo de 60 dias [D2 p. 5] e 30 dias [D1 p. 3–4]." onDocPage={onDocPage} />);
    await user.click(screen.getByRole('button', { name: 'Abrir o documento 2 na página 5' }));
    expect(onDocPage).toHaveBeenCalledWith(2, 5);
    expect(screen.getByRole('button', { name: 'Abrir o documento 1 na página 3' })).toHaveTextContent('D1 p. 3–4');
  });
});

describe('ReviewStatsCard', () => {
  it('mostra o desempenho calculado pela API', async () => {
    render(wrap(<ReviewStatsCard />));
    expect(await screen.findByText('75%')).toBeInTheDocument();
    expect(screen.getByText('9 de 12')).toBeInTheDocument();
    expect(screen.getByText('Dias seguidos').nextElementSibling).toHaveTextContent('3');
    expect(screen.getByText(/2 fácil, 5 bom, 2 difícil e 3 errei/)).toBeInTheDocument();
  });
});
