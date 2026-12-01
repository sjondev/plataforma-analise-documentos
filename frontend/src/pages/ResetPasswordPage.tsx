import { useState, type FormEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';
import { TextField } from '../components/TextField';
import { Button } from '../components/Button';
import { Alert } from '../components/Alert';
import { resetPassword } from '../features/auth/api';
import { useFormErrors } from '../features/auth/useFormErrors';
import { PasswordHint } from '../features/auth/PasswordHint';
import { validatePassword } from '../features/auth/validation';
import styles from './forms.module.css';

export function ResetPasswordPage() {
  const [params] = useSearchParams();
  const userId = params.get('userId');
  const token = params.get('token');
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);
  const errors = useFormErrors<'newPassword' | 'confirm' | 'token'>();

  async function submit(event: FormEvent) {
    event.preventDefault();
    errors.reset();
    const passwordError = validatePassword(password);
    const confirmError = confirm === password ? undefined : 'As senhas não são iguais.';
    if (passwordError || confirmError) {
      errors.setFields({ newPassword: passwordError, confirm: confirmError });
      return;
    }
    setBusy(true);
    try {
      await resetPassword({ userId: userId!, token: token!, newPassword: password });
      setDone(true);
    } catch (error) {
      errors.fromApi(error, ['newPassword', 'token']);
    } finally {
      setBusy(false);
    }
  }

  if (!userId || !token) {
    return (
      <AuthLayout title="Link inválido" footer={<Link to="/esqueci-a-senha">Pedir um novo link</Link>}>
        <Alert tone="danger">Este link está incompleto. Abra de novo o link do e-mail ou peça um novo.</Alert>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout title="Criar nova senha" footer={<Link to="/entrar">Voltar para entrar</Link>}>
      {done ? (
        <div className={styles.result}>
          <Alert tone="success" title="Senha alterada">
            Por segurança, encerramos todas as sessões abertas. Entre de novo com a senha nova.
          </Alert>
          <Link to="/entrar">Entrar</Link>
        </div>
      ) : (
        <form className={styles.form} onSubmit={submit} noValidate>
          {(errors.general || errors.fields.token) && (
            <Alert tone="danger">
              {errors.fields.token ?? errors.general} {errors.fields.token && <Link to="/esqueci-a-senha">Pedir novo link</Link>}
            </Alert>
          )}
          <TextField
            label="Nova senha"
            type="password"
            autoComplete="new-password"
            revealable
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            error={errors.fields.newPassword}
            hint={<PasswordHint value={password} />}
          />
          <TextField
            label="Repita a nova senha"
            type="password"
            autoComplete="new-password"
            value={confirm}
            onChange={(e) => setConfirm(e.target.value)}
            error={errors.fields.confirm}
          />
          <Button type="submit" fullWidth loading={busy}>
            Salvar senha
          </Button>
        </form>
      )}
    </AuthLayout>
  );
}
