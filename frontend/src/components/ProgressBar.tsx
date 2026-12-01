import styles from './ProgressBar.module.css';

/** Barra de progresso acessível. Sem valor = indeterminada (animação contínua). */
export function ProgressBar({ value, label, tone = 'accent' }: { value?: number; label: string; tone?: 'accent' | 'danger' }) {
  const indeterminate = value === undefined;
  return (
    <div
      className={`${styles.track} ${indeterminate ? styles.indeterminate : ''} ${tone === 'danger' ? styles.danger : ''}`}
      role="progressbar"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={indeterminate ? undefined : Math.round(value)}
    >
      <span className={styles.fill} style={indeterminate ? undefined : { width: `${Math.max(2, Math.min(100, value))}%` }} />
    </div>
  );
}
