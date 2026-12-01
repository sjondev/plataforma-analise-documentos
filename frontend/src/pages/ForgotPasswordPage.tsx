import { useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { AuthLayout } from '../layouts/AuthLayout';
import { TextField } from '../components/TextField';
import { Button } from '../components/Button';
import { Alert } from '../components/Alert';
import { forgotPassword } from '../features/auth/api';
import { useFormErrors } from '../features/auth/useFormErrors';
import { validateEmail } from '../features/auth/validation';
import styles from './forms.module.css';

export function ForgotPasswordPage() {
  const [email, setEmail] = useState('');
  const [busy, setBusy] = useState(false);
  const [sent, setSent] = useState(false);
  const errors = useFormErrors<'email'>();

  async function submit(event: FormEvent) {
    event.preventDefault();
    errors.reset();
    const emailError = validateEmail(email);
    if (emailError) {
      errors.setFields({ email: emailError });
      return;
    }
    setBusy(true);
    try {
      await forgotPassword(email.trim());
      setSent(true);
    } catch (error) {
      errors.fromApi(error, ['email']);
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthLayout
      title="Esqueci a senha"
      subtitle="Vamos enviar um link para você criar uma senha nova."
      footer={<Link to="/entrar">Voltar para entrar</Link>}
    >
      {sent ? (
        <Alert tone="success" title="Pronto">
          Se existir uma conta com <strong>{email.trim()}</strong>, você vai receber o link em instantes. Ele vale por 2 horas.
        </Alert>
      ) : (
        <form className={styles.form} onSubmit={submit} noValidate>
          {errors.general && <Alert tone="danger">{errors.general}</Alert>}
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
          <Button type="submit" fullWidth loading={busy}>
            Enviar link
          </Button>
        </form>
      )}
    </AuthLayout>
  );
}
