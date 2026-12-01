import { useEffect, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import type { DocumentItem } from './api';
import { documentKeys, patchDocumentInCache } from './hooks';

interface ProgressMessage {
  documentId: string;
  status: DocumentItem['status'];
  stage: DocumentItem['stage'];
  pagesProcessed: number;
  pageCount: number | null;
  progressPercent: number;
  failureReason: string | null;
}

export type RealtimeStatus = 'connecting' | 'connected' | 'reconnecting' | 'offline';

/**
 * Canal em tempo real com a API (SignalR). Atualiza a biblioteca enquanto o worker processa.
 * Se a conexão cair, reconecta sozinho; ao voltar, recarrega as listas para não perder nada.
 */
export function useDocumentRealtime(enabled: boolean) {
  const client = useQueryClient();
  const [status, setStatus] = useState<RealtimeStatus>('connecting');

  useEffect(() => {
    if (!enabled) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/documents')
      .withAutomaticReconnect([0, 2000, 5000, 10_000, 20_000, 30_000])
      .withStatefulReconnect()
      .configureLogging(LogLevel.None)
      .build();

    connection.on('documentProgress', (message: ProgressMessage) => {
      patchDocumentInCache(client, message.documentId, (doc) => ({
        ...doc,
        status: message.status,
        stage: message.stage,
        pagesProcessed: message.pagesProcessed,
        pageCount: message.pageCount,
        progressPercent: message.progressPercent,
        failureReason: message.failureReason,
      }));
      if (message.status === 'Ready' || message.status === 'Failed') {
        // Contagens (páginas sem texto etc.) vêm completas da API.
        void client.invalidateQueries({ queryKey: documentKeys.detail(message.documentId) });
        void client.invalidateQueries({ queryKey: documentKeys.lists });
      }
    });
    connection.onreconnecting(() => setStatus('reconnecting'));
    connection.onreconnected(() => {
      setStatus('connected');
      void client.invalidateQueries({ queryKey: documentKeys.all });
    });
    connection.onclose(() => setStatus('offline'));

    let stopped = false;
    const start = async (attempt = 0) => {
      try {
        await connection.start();
        if (!stopped) setStatus('connected');
      } catch {
        if (stopped) return;
        setStatus('offline');
        // Tenta de novo com espera crescente (a API pode estar reiniciando).
        setTimeout(
          () => connection.state === HubConnectionState.Disconnected && !stopped && void start(attempt + 1),
          Math.min(30_000, 2000 * 2 ** attempt),
        );
      }
    };
    void start();

    return () => {
      stopped = true;
      void connection.stop();
    };
  }, [client, enabled]);

  return status;
}
