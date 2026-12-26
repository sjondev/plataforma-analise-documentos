import { api, readProblem } from '../../services/api/client';
import { ApiError, NetworkError } from '../../services/api/errors';
import type { components } from '../../services/api/schema';

export type Highlight = components['schemas']['HighlightResponse'];
export type HighlightRect = components['schemas']['HighlightRect'];
export type Flashcard = components['schemas']['FlashcardResponse'];
export type DueFlashcards = components['schemas']['DueFlashcardsResponse'];
export type ReviewGrade = components['schemas']['ReviewGrade'];
export type StudyGeneration = components['schemas']['StudyGenerationResponse'];
export type StudyGenerationKind = components['schemas']['StudyGenerationKind'];
export type QuizSummary = components['schemas']['QuizSummaryResponse'];
export type Quiz = components['schemas']['QuizResponse'];
export type QuizAttempt = components['schemas']['QuizAttemptResponse'];
export type Comparison = components['schemas']['ComparisonResponse'];
export type Dashboard = components['schemas']['DashboardResponse'];
export type ActivityItem = components['schemas']['ActivityItem'];
export type History = components['schemas']['HistoryResponse'];
export type ReviewStats = components['schemas']['ReviewStatsResponse'];

export type HighlightColor = 'yellow' | 'green' | 'blue' | 'pink';

// Destaques e anotações

export async function listHighlights(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/highlights', { params: { path: { documentId } } });
  return data!;
}

export async function createHighlight(
  documentId: string,
  body: { page: number; rects: HighlightRect[] | null; quote: string | null; color: HighlightColor; note: string | null },
) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/highlights', { params: { path: { documentId } }, body });
  return data!;
}

export async function updateHighlight(documentId: string, id: string, body: { color: HighlightColor; note: string | null }) {
  const { data } = await api.PUT('/api/v1/documents/{documentId}/highlights/{id}', { params: { path: { documentId, id } }, body });
  return data!;
}

export async function deleteHighlight(documentId: string, id: string) {
  await api.DELETE('/api/v1/documents/{documentId}/highlights/{id}', { params: { path: { documentId, id } } });
}

// Geração pela IA

export async function requestGeneration(documentId: string, kind: StudyGenerationKind, count: number, topic: string | null) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/study/generations', {
    params: { path: { documentId } },
    body: { kind, count, topic },
  });
  return data!;
}

export async function listGenerations(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/study/generations', { params: { path: { documentId } } });
  return data!;
}

// Flashcards

export async function listFlashcards(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/flashcards', { params: { path: { documentId } } });
  return data!;
}

export interface FlashcardInput {
  front: string;
  back: string;
  page: number | null;
  topic: string | null;
}

export async function createFlashcard(documentId: string, body: FlashcardInput) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/flashcards', { params: { path: { documentId } }, body });
  return data!;
}

export async function updateFlashcard(documentId: string, id: string, body: FlashcardInput) {
  const { data } = await api.PUT('/api/v1/documents/{documentId}/flashcards/{id}', { params: { path: { documentId, id } }, body });
  return data!;
}

export async function deleteFlashcard(documentId: string, id: string) {
  await api.DELETE('/api/v1/documents/{documentId}/flashcards/{id}', { params: { path: { documentId, id } } });
}

export async function dueFlashcards(documentId?: string) {
  const { data } = await api.GET('/api/v1/flashcards/due', { params: { query: { documentId, limit: 100 } } });
  return data!;
}

export async function reviewFlashcard(id: string, grade: ReviewGrade) {
  const { data } = await api.POST('/api/v1/flashcards/{id}/review', { params: { path: { id } }, body: { grade } });
  return data!;
}

// Questionários

export async function reviewStats(days = 30, documentId?: string) {
  const { data } = await api.GET('/api/v1/flashcards/stats', { params: { query: { days, documentId } } });
  return data!;
}

export async function listQuizzes(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/quizzes', { params: { path: { documentId } } });
  return data!;
}

export async function getQuiz(quizId: string) {
  const { data } = await api.GET('/api/v1/quizzes/{quizId}', { params: { path: { quizId } } });
  return data!;
}

export async function submitQuiz(quizId: string, answers: (number | null)[]) {
  // A API aceita null (questão em branco); o gerador do OpenAPI não marca itens de lista como anuláveis.
  const { data } = await api.POST('/api/v1/quizzes/{quizId}/attempts', {
    params: { path: { quizId } },
    body: { answers: answers as number[] },
  });
  return data!;
}

export async function deleteQuiz(quizId: string) {
  await api.DELETE('/api/v1/quizzes/{quizId}', { params: { path: { quizId } } });
}

// Comparações

export async function listComparisons() {
  const { data } = await api.GET('/api/v1/comparisons');
  return data!;
}

export async function getComparison(id: string) {
  const { data } = await api.GET('/api/v1/comparisons/{id}', { params: { path: { id } } });
  return data!;
}

export async function createComparison(documentIds: string[], instruction: string | null) {
  const { data } = await api.POST('/api/v1/comparisons', { body: { documentIds, instruction } });
  return data!;
}

export async function deleteComparison(id: string) {
  await api.DELETE('/api/v1/comparisons/{id}', { params: { path: { id } } });
}

// Painel e histórico

export async function getDashboard() {
  const { data } = await api.GET('/api/v1/dashboard');
  return data!;
}

export async function getHistory(before?: string) {
  const { data } = await api.GET('/api/v1/history', { params: { query: { limit: 30, before } } });
  return data!;
}

// Exportação

export type ExportFormat = 'Md' | 'Pdf';

export const exportUrls = {
  analysis: (documentId: string, analysisId: string, format: ExportFormat) =>
    `/api/v1/documents/${documentId}/analyses/${analysisId}/export?format=${format}`,
  comparison: (id: string, format: ExportFormat) => `/api/v1/comparisons/${id}/export?format=${format}`,
};

/** Baixa um arquivo da API (com o cookie de sessão) e entrega ao navegador com o nome que a API definiu. */
export async function downloadFile(url: string) {
  let response: Response;
  try {
    response = await fetch(url, { credentials: 'same-origin' });
  } catch {
    throw new NetworkError();
  }
  if (!response.ok) throw new ApiError(response.status, await readProblem(response));
  const blob = await response.blob();
  const disposition = response.headers.get('Content-Disposition') ?? '';
  const star = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1];
  const plain = /filename="?([^";]+)"?/i.exec(disposition)?.[1];
  const name = star ? decodeURIComponent(star) : (plain ?? 'exportacao');
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = name;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 10_000);
}
