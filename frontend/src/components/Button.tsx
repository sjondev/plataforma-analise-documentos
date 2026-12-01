import type { ButtonHTMLAttributes, ReactNode } from 'react';
import styles from './Button.module.css';
import { Spinner } from './Spinner';

type Variant = 'primary' | 'secondary' | 'ghost' | 'danger';

interface Props extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: Variant;
  loading?: boolean;
  fullWidth?: boolean;
  icon?: ReactNode;
}

export function Button({ variant = 'primary', loading = false, fullWidth = false, icon, children, disabled, className, ...rest }: Props) {
  const classes = [styles.button, styles[variant], fullWidth ? styles.full : '', className ?? ''].join(' ');
  return (
    <button className={classes} disabled={disabled || loading} aria-busy={loading || undefined} {...rest}>
      {loading ? <Spinner size={18} /> : icon}
      <span>{children}</span>
    </button>
  );
}
