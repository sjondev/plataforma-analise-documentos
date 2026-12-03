import { useState } from 'react';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { errorMessage } from '../../services/api/errors';
import { RichText } from '../ai/RichText';
import { acceptConfidentialTerm, isTermChanged, type ConfidentialTerm } from './api';

/**
 * Termo do modo sigiloso, mostrado antes do primeiro uso e sempre que o texto muda de versão.
 * O aceite é gravado na conta (versão, data e navegador).
 */
export function ConfidentialTermDialog({
  userId,
  term,
  onAccepted,
  onCancel,
  onChanged,
}: {
  userId: string;
  term: ConfidentialTerm;
  onAccepted: (term: ConfidentialTerm) => void;
  onCancel: () => void;
  /** O termo mudou enquanto estava aberto: recarregar o texto. */
  onChanged: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const accept = async () => {
    setBusy(true);
    setError(null);
    try {
      onAccepted(await acceptConfidentialTerm(userId, term.version));
    } catch (e) {
      if (isTermChanged(e)) {
        setError('O termo foi atualizado. Leia a nova versão.');
        onChanged();
      } else setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog
      open
      onClose={onCancel}
      title={term.title}
      footer={
        <>
          <Button variant="secondary" onClick={onCancel} disabled={busy}>
            Agora não
          </Button>
          <Button onClick={() => void accept()} loading={busy}>
            Li e aceito
          </Button>
        </>
      }
    >
      {term.acceptedVersion != null && (
        <Alert tone="info">
          O termo mudou desde o seu último aceite (versão {term.acceptedVersion}). Leia a versão {term.version}.
        </Alert>
      )}
      {error && <Alert tone="danger">{error}</Alert>}
      <RichText text={term.text} />
      <p>
        <small>Versão {term.version}. O aceite fica registrado na sua conta com a data e o navegador.</small>
      </p>
    </Dialog>
  );
}
