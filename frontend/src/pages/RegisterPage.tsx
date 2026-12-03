import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';
import { TextField } from '../components/TextField';
import { Button } from '../components/Button';
import { Alert } from '../components/Alert';
import { Icon } from '../components/Icon';
import { register, resendConfirmation } from '../features/auth/api';
import { useFormErrors } from '../features/auth/useFormErrors';
import { PasswordHint } from '../features/auth/PasswordHint';
import { validateEmail, validateName, validatePassword } from '../features/auth/validation';
import styles from './forms.module.css';

export function RegisterPage() {
  const [displayName, setDisplayName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);
  const [resent, setResent] = useState(false);
  const errors = useFormErrors<'displayName' | 'email' | 'password'>();

  async function submit(event: FormEvent) {
    event.preventDefault();
    errors.reset();
    const local = { displayName: validateName(displayName), email: validateEmail(email), password: validatePassword(password) };
    if (local.displayName || local.email || local.password) {
      errors.setFields(local);
      return;
    }
    setBusy(true);
    try {
      await register({ displayName: displayName.trim(), email: email.trim(), password });
      setDone(true);
    } catch (error) {
      errors.fromApi(error, ['displayName', 'email', 'password']);
    } finally {
      setBusy(false);
    }
  }

  if (done) {
    return (
      <AuthLayout title="Confira seu e-mail" footer={<Link to="/entrar">Voltar para entrar</Link>}>
        <div className={styles.result}>
          <span className={styles.resultIcon}>
            <Icon name="mail" size={26} />
          </span>
          <p>
            Enviamos um link de confirmação para <strong>{email.trim()}</strong>. Abra o e-mail e toque no link para ativar sua conta.
          </p>
          <p className={styles.muted}>Não chegou? Veja a pasta de spam ou peça outro link.</p>
          {resent ? (
            <Alert tone="success">Link reenviado.</Alert>
          ) : (
            <Button
              variant="secondary"
              onClick={async () => {
                await resendConfirmation(email.trim()).catch(() => undefined);
                setResent(true);
              }}
            >
              Reenviar link
            </Button>
          )}
        </div>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout
      title="Criar conta"
      subtitle="Leia, ouça e entenda seus PDFs com ajuda de IA."
      footer={
        <>
          Já tem conta? <Link to="/entrar">Entrar</Link>
        </>
      }
    >
      <form className={styles.form} onSubmit={submit} noValidate>
        {errors.general && <Alert tone="danger">{errors.general}</Alert>}
        <TextField
          label="Nome"
          autoComplete="name"
          value={displayName}
          onChange={(e) => setDisplayName(e.target.value)}
          error={errors.fields.displayName}
        />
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
          autoComplete="new-password"
          revealable
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.fields.password}
          hint={<PasswordHint value={password} />}
        />
        <Button type="submit" fullWidth loading={busy}>
          Criar conta
        </Button>
        <p className={styles.legalNote}>
          Ao criar a conta, você concorda com os <Link to="/termos">termos de uso</Link> e a{' '}
          <Link to="/privacidade">política de privacidade</Link>.
        </p>
      </form>
    </AuthLayout>
  );
}
