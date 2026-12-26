import { useEffect } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import * as ai from './api';
import { documentKeys } from '../documents/hooks';
import { applyStudyProgress, type StudyJobMessage } from '../study/hooks';

export const aiKeys = {
  status: ['ai', 'status'] as const,
  coverage: (id: string) => ['ai', 'coverage', id] as const,
  elements: (id: string) => ['ai', 'elements', id] as const,
  analyses: (id: string) => ['ai', 'analyses', id] as const,
  conversations: (id: string) => ['ai', 'conversations', id] as const,
  conversation: (id: string) => ['ai', 'conversation', id] as const,
  progress: (analysisId: string) => ['ai', 'progress', analysisId] as const,
};

export interface AnalysisProgress {
  percent: number;
  step: string | null;
}

export function useAiStatus() {
  return useQuery({ queryKey: aiKeys.status, queryFn: ai.getAiStatus, staleTime: 30_000 });
}

/**
 * Tempo real do assistente: progresso da indexação, da análise visual e das análises do documento aberto.
 * Sem conexão, as telas continuam funcionando com atualização periódica.
 */
export function useInsightsRealtime(documentId: string) {
  const client = useQueryClient();
  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/documents')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();
    connection.on('documentInsights', (message: { documentId: string }) => {
      if (message.documentId !== documentId) return;
      void client.invalidateQueries({ queryKey: documentKeys.detail(documentId) });
      void client.invalidateQueries({ queryKey: aiKeys.coverage(documentId) });
      void client.invalidateQueries({ queryKey: aiKeys.elements(documentId) });
    });
    connection.on('analysisProgress', (message: { analysisId: string; documentId: string; percent: number; step: string | null }) => {
      if (message.documentId !== documentId) return;
      client.setQueryData(aiKeys.progress(message.analysisId), { percent: message.percent, step: message.step });
      void client.invalidateQueries({ queryKey: aiKeys.analyses(documentId) });
      void client.invalidateQueries({ queryKey: aiKeys.status });
    });
    connection.on('studyProgress', (message: StudyJobMessage) => applyStudyProgress(client, message));
    void connection.start().catch(() => undefined);
    return () => void connection.stop();
  }, [client, documentId]);
}
