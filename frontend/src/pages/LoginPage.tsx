import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';
import { TextField } from '../components/TextField';
import { Button } from '../components/Button';
import { Alert } from '../components/Alert';
import { useLogin } from '../features/auth/useSession';
import { useFormErrors } from '../features/auth/useFormErrors';
import { resendConfirmation } from '../features/auth/api';
import { ApiError } from '../services/api/errors';
import { validateEmail } from '../features/auth/validation';
import styles from './forms.module.css';

export function LoginPage() {
  const navigate = useNavigate();
  const location = useLocation();
  const from = (location.state as { from?: string } | null)?.from ?? '/';
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [rememberMe, setRememberMe] = useState(true);
  const [needsConfirmation, setNeedsConfirmation] = useState(false);
  const [resent, setResent] = useState(false);
  const errors = useFormErrors<'email' | 'password'>();
  const login = useLogin();

  async function submit(event: FormEvent) {
    event.preventDefault();
    errors.reset();
    setNeedsConfirmation(false);
    const emailError = validateEmail(email);
    const passwordError = password ? undefined : 'Informe a senha.';
    if (emailError || passwordError) {
      errors.setFields({ email: emailError, password: passwordError });
      return;
    }
    try {
      await login.mutateAsync({ email: email.trim(), password, rememberMe });
      navigate(from, { replace: true });
    } catch (error) {
      if (error instanceof ApiError && error.status === 403) setNeedsConfirmation(true);
      errors.fromApi(error, ['email', 'password']);
    }
  }

  async function resend() {
    await resendConfirmation(email.trim()).catch(() => undefined);
    setResent(true);
  }

  return (
    <AuthLayout
      title="Entrar"
      subtitle="Continue lendo e ouvindo seus documentos."
      footer={
        <>
          Ainda não tem conta? <Link to="/criar-conta">Criar conta</Link>
        </>
      }
    >
      <form className={styles.form} onSubmit={submit} noValidate>
        {new URLSearchParams(location.search).get('conta') === 'excluida' && (
          <Alert tone="success">Sua conta e todos os seus dados foram excluídos.</Alert>
        )}
        {errors.general && (
          <Alert tone={needsConfirmation ? 'warning' : 'danger'}>
            {errors.general}
            {needsConfirmation && (
              <div className={styles.inlineAction}>
                {resent ? (
                  'Enviamos um novo link. Confira sua caixa de entrada e o spam.'
                ) : (
                  <button type="button" className={styles.linkButton} onClick={resend}>
                    Reenviar link de confirmação
                  </button>
                )}
              </div>
            )}
          </Alert>
        )}
        <TextField
          label="E-mail"
          type="email"
          autoComplete="email"
          inputMode="email"
          autoCapitalize="none"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          error={errors.fields.email}
        />
        <TextField
          label="Senha"
          type="password"
          autoComplete="current-password"
          revealable
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.fields.password}
        />
        <div className={styles.row}>
          <label className={styles.checkbox}>
            <input type="checkbox" checked={rememberMe} onChange={(e) => setRememberMe(e.target.checked)} />
            Manter conectado
          </label>
          <Link to="/esqueci-a-senha">Esqueci a senha</Link>
        </div>
        <Button type="submit" fullWidth loading={login.isPending}>
          Entrar
        </Button>
      </form>
    </AuthLayout>
  );
}
