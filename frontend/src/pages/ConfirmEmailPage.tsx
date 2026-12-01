import { useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';
import { Alert } from '../components/Alert';
import { Spinner } from '../components/Spinner';
import { Icon } from '../components/Icon';
import { confirmEmail } from '../features/auth/api';
import { errorMessage } from '../services/api/errors';
import styles from './forms.module.css';

type State = { kind: 'loading' } | { kind: 'done' } | { kind: 'error'; message: string };

export function ConfirmEmailPage() {
  const [params] = useSearchParams();
  const [state, setState] = useState<State>({ kind: 'loading' });
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return; // StrictMode roda efeitos duas vezes; o link só pode ser usado uma.
    started.current = true;
    const userId = params.get('userId');
    const token = params.get('token');
    if (!userId || !token) {
      setState({ kind: 'error', message: 'Este link está incompleto. Abra de novo o link do e-mail.' });
      return;
    }
    confirmEmail({ userId, token })
      .then(() => setState({ kind: 'done' }))
      .catch((error: unknown) => setState({ kind: 'error', message: errorMessage(error) }));
  }, [params]);

  return (
    <AuthLayout title="Confirmação de e-mail" footer={<Link to="/entrar">Ir para entrar</Link>}>
      {state.kind === 'loading' && (
        <p className={styles.muted} style={{ display: 'flex', gap: 12, alignItems: 'center' }}>
          <Spinner /> Confirmando seu e-mail…
        </p>
      )}
      {state.kind === 'done' && (
        <div className={styles.result}>
          <span className={styles.resultIcon}>
            <Icon name="check" size={26} />
          </span>
          <p>E-mail confirmado. Agora você já pode entrar.</p>
          <Link to="/entrar">Entrar na minha conta</Link>
        </div>
      )}
      {state.kind === 'error' && (
        <Alert tone="danger" title="Não foi possível confirmar">
          {state.message}
        </Alert>
      )}
    </AuthLayout>
  );
}
