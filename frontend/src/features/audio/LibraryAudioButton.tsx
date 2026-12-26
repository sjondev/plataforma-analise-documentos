import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Icon } from '../../components/Icon';
import { errorMessage } from '../../services/api/errors';
import { audioFileUrl, createAudio, retryAudio } from './api';
import { useAudioStatus } from './hooks';
import { downloadWhenReady, libraryAudioKey, useLibraryAudios } from './libraryAudio';
import styles from './LibraryAudioButton.module.css';

/**
 * Botão "Baixar áudio" da biblioteca, ao lado do play. Um toque:
 * - áudio do documento inteiro pronto: baixa o MP3;
 * - ainda não existe (ou falhou): pede ao servidor com a voz padrão e baixa sozinho quando ficar pronto;
 * - sendo gerado: mostra quanto falta.
 */
export function LibraryAudioButton({ documentId, title }: { documentId: string; title: string }) {
  const client = useQueryClient();
  const status = useAudioStatus();
  const audios = useLibraryAudios();
  const [error, setError] = useState<string | null>(null);
  const audio = audios.data?.find((a) => a.documentId === documentId);

  const generate = useMutation({
    mutationFn: () => (audio?.status === 'Failed' ? retryAudio(documentId, audio.audioId) : createAudio(documentId, {})),
    onMutate: () => downloadWhenReady(documentId),
    onSuccess: () => void client.invalidateQueries({ queryKey: libraryAudioKey }),
    onError: (e) => setError(errorMessage(e)),
  });

  if (!status.data?.available && audio?.status !== 'Ready') return null;

  if (audio?.status === 'Ready') {
    return (
      <a
        className={styles.button}
        href={audioFileUrl(documentId, audio.audioId)}
        download
        aria-label={`Baixar o áudio de ${title} (MP3)`}
        title="Baixar o áudio (MP3)"
      >
        <Icon name="download" size={20} />
      </a>
    );
  }

  if (audio && (audio.status === 'Queued' || audio.status === 'Generating') && !generate.isPending) {
    const percent = audio.status === 'Generating' ? audio.progressPercent : 0;
    return (
      <span
        className={`${styles.button} ${styles.working}`}
        role="status"
        aria-label={`Gerando o áudio de ${title}: ${percent}%. Ele é baixado sozinho quando ficar pronto.`}
        title="Gerando o áudio; ele é baixado sozinho quando ficar pronto"
        style={{ '--percent': `${percent}%` } as React.CSSProperties}
      >
        <span className={styles.percent}>{audio.status === 'Generating' ? `${percent}%` : '…'}</span>
      </span>
    );
  }

  return (
    <>
      <button
        type="button"
        className={styles.button}
        onClick={() => generate.mutate()}
        disabled={generate.isPending}
        aria-label={`Gerar e baixar o áudio de ${title}`}
        title="Gerar e baixar o áudio (MP3)"
      >
        <Icon name="download" size={20} />
      </button>
      {error && (
        <Dialog open onClose={() => setError(null)} title="Não deu para gerar o áudio">
          <Alert tone="danger">{error}</Alert>
          <Button onClick={() => setError(null)}>Entendi</Button>
        </Dialog>
      )}
    </>
  );
}
