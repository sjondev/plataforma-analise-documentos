import { useEffect } from 'react';
import { useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import * as study from './api';

export const studyKeys = {
  all: ['study'] as const,
  highlights: (documentId: string) => ['study', 'highlights', documentId] as const,
  generations: (documentId: string) => ['study', 'generations', documentId] as const,
  flashcards: (documentId: string) => ['study', 'flashcards', documentId] as const,
  due: (documentId?: string) => ['study', 'due', documentId ?? 'all'] as const,
  quizzes: (documentId: string) => ['study', 'quizzes', documentId] as const,
  quiz: (quizId: string) => ['study', 'quiz', quizId] as const,
  comparisons: ['study', 'comparisons'] as const,
  comparison: (id: string) => ['study', 'comparison', id] as const,
  progress: (jobId: string) => ['study', 'progress', jobId] as const,
  dashboard: ['study', 'dashboard'] as const,
  history: ['study', 'history'] as const,
  reviewStats: (days: number) => ['study', 'review-stats', days] as const,
};

export interface JobProgress {
  percent: number;
  step: string | null;
}

export interface StudyJobMessage {
  jobId: string;
  kind: 'Flashcards' | 'Quiz' | 'Comparison';
  documentId: string | null;
  status: string;
  percent: number;
  step: string | null;
}

/** Aplica um aviso de andamento (SignalR "studyProgress") ao cache. */
export function applyStudyProgress(client: QueryClient, message: StudyJobMessage) {
  client.setQueryData(studyKeys.progress(message.jobId), { percent: message.percent, step: message.step });
  const finished = message.status === 'Done' || message.status === 'Failed';
  if (message.documentId) {
    void client.invalidateQueries({ queryKey: studyKeys.generations(message.documentId) });
    if (finished) {
      void client.invalidateQueries({ queryKey: studyKeys.flashcards(message.documentId) });
      void client.invalidateQueries({ queryKey: studyKeys.quizzes(message.documentId) });
      void client.invalidateQueries({ queryKey: ['study', 'due'] });
    }
  }
  if (message.kind === 'Comparison') {
    void client.invalidateQueries({ queryKey: studyKeys.comparisons });
    void client.invalidateQueries({ queryKey: studyKeys.comparison(message.jobId) });
  }
  if (finished) void client.invalidateQueries({ queryKey: ['ai', 'status'] });
}

/** Tempo real das comparações (fora do leitor). Sem conexão, as telas atualizam periodicamente. */
export function useStudyRealtime() {
  const client = useQueryClient();
  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/documents')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();
    connection.on('studyProgress', (message: StudyJobMessage) => applyStudyProgress(client, message));
    void connection.start().catch(() => undefined);
    return () => void connection.stop();
  }, [client]);
}

export function useJobProgress(jobId: string) {
  return useQuery<JobProgress | null>({ queryKey: studyKeys.progress(jobId), queryFn: () => null, enabled: false, initialData: null }).data;
}

const running = (status: string) => status === 'Queued' || status === 'Running';

export function useGenerations(documentId: string) {
  return useQuery({
    queryKey: studyKeys.generations(documentId),
    queryFn: () => study.listGenerations(documentId),
    refetchInterval: (query) => (query.state.data?.some((g) => running(g.status)) ? 4000 : false),
  });
}

export function useHighlights(documentId: string) {
  return useQuery({ queryKey: studyKeys.highlights(documentId), queryFn: () => study.listHighlights(documentId) });
}

export function useFlashcards(documentId: string) {
  return useQuery({ queryKey: studyKeys.flashcards(documentId), queryFn: () => study.listFlashcards(documentId) });
}

export function useDue(documentId?: string) {
  return useQuery({ queryKey: studyKeys.due(documentId), queryFn: () => study.dueFlashcards(documentId) });
}

export function useReviewStats(days = 30) {
  return useQuery({ queryKey: studyKeys.reviewStats(days), queryFn: () => study.reviewStats(days) });
}

export function useQuizzes(documentId: string) {
  return useQuery({ queryKey: studyKeys.quizzes(documentId), queryFn: () => study.listQuizzes(documentId) });
}

export function useComparisons() {
  return useQuery({
    queryKey: studyKeys.comparisons,
    queryFn: study.listComparisons,
    refetchInterval: (query) => (query.state.data?.some((c) => running(c.status)) ? 5000 : false),
  });
}

export { running as isRunning };

export function useDashboard() {
  return useQuery({ queryKey: studyKeys.dashboard, queryFn: study.getDashboard, staleTime: 15_000 });
}
