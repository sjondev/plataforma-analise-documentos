import { MIN_PASSWORD, passwordStrength } from './validation';
import styles from '../../pages/forms.module.css';

const labels = ['', 'Senha aceitável', 'Senha boa', 'Senha forte'];

export function PasswordHint({ value }: { value: string }) {
  const level = passwordStrength(value);
  return (
    <>
      <span>{level === 0 ? `Use pelo menos ${MIN_PASSWORD} caracteres. Uma frase fácil de lembrar funciona bem.` : labels[level]}</span>
      <div className={styles.strength} data-level={level} aria-hidden="true">
        <span />
        <span />
        <span />
      </div>
    </>
  );
}
