import { useEffect } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { getAudioStatus, listAudios, type Audio } from './api';

export const audioKeys = {
  status: ['audio', 'status'] as const,
  list: (documentId: string) => ['audio', 'list', documentId] as const,
};

export function useAudioStatus(enabled = true) {
  return useQuery({ queryKey: audioKeys.status, queryFn: getAudioStatus, staleTime: 30_000, enabled });
}

const inProgress = (a: Audio) => a.status === 'Queued' || a.status === 'Generating';

interface AudioProgressMessage {
  audioId: string;
  documentId: string;
  status: Audio['status'];
  progressPercent: number;
  failureReason: string | null;
}

/**
 * Áudios do documento, com o andamento em tempo real (SignalR "audioProgress").
 * Se o tempo real cair, atualiza a cada 10 s enquanto houver áudio sendo gerado.
 */
export function useDocumentAudios(documentId: string, enabled = true) {
  const client = useQueryClient();
  const query = useQuery({
    queryKey: audioKeys.list(documentId),
    queryFn: () => listAudios(documentId),
    enabled,
    refetchInterval: (q) => (q.state.data?.some(inProgress) ? 10_000 : false),
  });

  useEffect(() => {
    if (!enabled) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/documents')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();
    connection.on('audioProgress', (message: AudioProgressMessage) => {
      if (message.documentId !== documentId) return;
      client.setQueryData<Audio[]>(audioKeys.list(documentId), (list) =>
        list?.map((a) =>
          a.id === message.audioId
            ? { ...a, status: message.status, progressPercent: message.progressPercent, failureReason: message.failureReason }
            : a,
        ),
      );
      // Pronto ou falhou: busca de novo para ter tamanho, duração e páginas puladas.
      if (message.status === 'Ready' || message.status === 'Failed') {
        void client.invalidateQueries({ queryKey: audioKeys.list(documentId) });
      }
    });
    void connection.start().catch(() => undefined);
    return () => void connection.stop();
  }, [client, documentId, enabled]);

  return query;
}
