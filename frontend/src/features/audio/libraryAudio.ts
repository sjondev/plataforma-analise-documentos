import { useEffect } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { audioFileUrl, listLibraryAudios, type LibraryAudio } from './api';

export const libraryAudioKey = ['audio', 'library'] as const;

const inProgress = (a: LibraryAudio) => a.status === 'Queued' || a.status === 'Generating';

// Documentos em que a pessoa tocou em "Baixar áudio" e o áudio ainda estava sendo gerado: baixa sozinho quando ficar pronto.
const pendingDownloads = new Set<string>();

export function downloadWhenReady(documentId: string) {
  pendingDownloads.add(documentId);
}

function download(documentId: string, audioId: string) {
  const link = document.createElement('a');
  link.href = audioFileUrl(documentId, audioId);
  link.download = '';
  document.body.appendChild(link);
  link.click();
  link.remove();
}

/** O áudio do documento inteiro de cada documento (consulta compartilhada por todas as linhas da biblioteca). */
export function useLibraryAudios(enabled = true) {
  return useQuery({
    queryKey: libraryAudioKey,
    queryFn: listLibraryAudios,
    enabled,
    refetchInterval: (q) => (q.state.data?.some(inProgress) ? 10_000 : false),
  });
}

/**
 * Chamar uma vez na biblioteca: acompanha o andamento pelo SignalR ("audioProgress") e baixa o MP3 sozinho quando
 * um áudio pedido pelo botão da biblioteca fica pronto.
 */
export function useLibraryAudiosLive(enabled = true) {
  const client = useQueryClient();
  const query = useLibraryAudios(enabled);

  useEffect(() => {
    if (!enabled) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/documents')
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();
    connection.on('audioProgress', (message: { audioId: string; status: LibraryAudio['status']; progressPercent: number }) => {
      client.setQueryData<LibraryAudio[]>(libraryAudioKey, (list) =>
        list?.map((a) => (a.audioId === message.audioId ? { ...a, status: message.status, progressPercent: message.progressPercent } : a)),
      );
      if (message.status === 'Ready' || message.status === 'Failed') void client.invalidateQueries({ queryKey: libraryAudioKey });
    });
    void connection.start().catch(() => undefined);
    return () => void connection.stop();
  }, [client, enabled]);

  useEffect(() => {
    for (const audio of query.data ?? []) {
      if (audio.status === 'Ready' && pendingDownloads.has(audio.documentId)) {
        pendingDownloads.delete(audio.documentId);
        download(audio.documentId, audio.audioId);
      } else if (audio.status === 'Failed') {
        pendingDownloads.delete(audio.documentId);
      }
    }
  }, [query.data]);

  return query;
}
