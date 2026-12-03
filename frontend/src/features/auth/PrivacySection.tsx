import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { Card } from '../../components/Card';
import { Button } from '../../components/Button';
import { Alert } from '../../components/Alert';
import { Dialog } from '../../components/Dialog';
import { TextField } from '../../components/TextField';
import { Icon } from '../../components/Icon';
import { ApiError, errorMessage } from '../../services/api/errors';
import { downloadFile } from '../study/api';
import { deleteAccount, exportDataUrl } from './api';
import { clearOffline } from '../offline/offlineStore';
import { forgetConfidentialTerm } from '../confidential/api';
import { sessionKey } from './useSession';
import styles from '../../pages/AccountPage.module.css';

/** Seus dados (LGPD): baixar tudo e excluir a conta. */
export function PrivacySection() {
  const [downloading, setDownloading] = useState(false);
  const [downloadError, setDownloadError] = useState<string | null>(null);
  const [confirming, setConfirming] = useState(false);

  async function download() {
    setDownloading(true);
    setDownloadError(null);
    try {
      await downloadFile(exportDataUrl);
    } catch (error) {
      setDownloadError(errorMessage(error));
    } finally {
      setDownloading(false);
    }
  }

  return (
    <Card className={styles.block}>
      <h2>Seus dados</h2>
      <p className={styles.muted}>
        Baixe uma cópia de tudo o que está na sua conta: documentos originais, texto das páginas, análises, conversas, flashcards, anotações
        e histórico. Veja como tratamos seus dados na <Link to="/privacidade">política de privacidade</Link>.
      </p>
      {downloadError && <Alert tone="danger">{downloadError}</Alert>}
      <div className={styles.actions}>
        <Button variant="secondary" icon={<Icon name="download" size={18} />} loading={downloading} onClick={download}>
          Baixar meus dados
        </Button>
        <Button variant="danger" icon={<Icon name="trash" size={18} />} onClick={() => setConfirming(true)}>
          Excluir conta
        </Button>
      </div>
      {confirming && <DeleteAccountDialog onClose={() => setConfirming(false)} />}
    </Card>
  );
}

function DeleteAccountDialog({ onClose }: { onClose: () => void }) {
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const client = useQueryClient();
  const navigate = useNavigate();

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await deleteAccount(password);
      await clearOffline();
      forgetConfidentialTerm();
      client.clear();
      client.setQueryData(sessionKey, null);
      navigate('/entrar?conta=excluida', { replace: true });
    } catch (e) {
      setError(e instanceof ApiError && e.status === 400 ? 'Senha incorreta.' : errorMessage(e));
      setBusy(false);
    }
  }

  return (
    <Dialog
      open
      onClose={onClose}
      title="Excluir conta"
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={busy}>
            Cancelar
          </Button>
          <Button variant="danger" type="submit" form="delete-account" loading={busy} disabled={!password}>
            Excluir definitivamente
          </Button>
        </>
      }
    >
      <form id="delete-account" onSubmit={submit} className={styles.dialogForm}>
        <Alert tone="danger">
          Isso apaga a conta e todos os documentos, análises, conversas, flashcards e anotações. Não dá para desfazer. Se quiser guardar uma
          cópia, baixe seus dados antes.
        </Alert>
        <TextField
          label="Digite sua senha para confirmar"
          type="password"
          autoComplete="current-password"
          revealable
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={error ?? undefined}
        />
      </form>
    </Dialog>
  );
}
