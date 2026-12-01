import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Logo } from '../components/Logo';
import styles from './AuthLayout.module.css';

/** Telas de conta: uma coluna calma, centrada, que funciona bem com o teclado do iPhone aberto. */
export function AuthLayout({
  title,
  subtitle,
  children,
  footer,
}: {
  title: string;
  subtitle?: ReactNode;
  children: ReactNode;
  footer?: ReactNode;
}) {
  return (
    <div className={styles.page}>
      <main className={styles.main}>
        <Link to="/" className={styles.brand} aria-label="Leitor, início">
          <Logo size={36} />
          <span>Leitor</span>
        </Link>
        <div className={styles.panel}>
          <header className={styles.header}>
            <h1>{title}</h1>
            {subtitle && <p className={styles.subtitle}>{subtitle}</p>}
          </header>
          {children}
        </div>
        {footer && <div className={styles.footer}>{footer}</div>}
      </main>
    </div>
  );
}
