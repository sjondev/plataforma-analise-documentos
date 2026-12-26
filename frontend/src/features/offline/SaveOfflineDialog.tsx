import { useEffect, useRef, useState } from 'react';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { ProgressBar } from '../../components/ProgressBar';
import { errorMessage } from '../../services/api/errors';
import type { DocumentItem } from '../documents/api';
import { useSaveOffline } from './hooks';

/** Baixa o PDF e o texto das páginas para ler e ouvir sem internet, mostrando o progresso. */
export function SaveOfflineDialog({ doc, onClose }: { doc: DocumentItem; onClose: () => void }) {
  const [percent, setPercent] = useState(0);
  const save = useSaveOffline(setPercent);
  const started = useRef(false);
  useEffect(() => {
    if (started.current) return;
    started.current = true;
    save.mutate(doc);
  }, [doc, save]);

  return (
    <Dialog
      open
      onClose={onClose}
      title="Guardar no aparelho"
      footer={<Button onClick={onClose}>{save.isPending ? 'Continuar em segundo plano' : 'Fechar'}</Button>}
    >
      {save.isPending && <ProgressBar value={percent} label="Baixando o documento" />}
      {save.isSuccess && (
        <Alert tone="success">
          <strong>{doc.title}</strong> está guardado neste aparelho. Dá para ler e ouvir sem internet. Ao sair da conta, ele é apagado
          daqui.
        </Alert>
      )}
      {save.isError && <Alert tone="danger">{errorMessage(save.error)}</Alert>}
      <p>
        Fica guardado só neste navegador, sem criptografia própria: use em aparelho pessoal. Destaques, anotações, chat e análises continuam
        precisando de internet.
      </p>
    </Dialog>
  );
}
