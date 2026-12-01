import { useRegisterSW } from 'virtual:pwa-register/react';
import { Button } from './Button';
import styles from './UpdatePrompt.module.css';

/** Quando há versão nova do app, pergunta antes de recarregar (não perde o que a pessoa está fazendo). */
export function UpdatePrompt() {
  const {
    needRefresh: [needRefresh, setNeedRefresh],
    updateServiceWorker,
  } = useRegisterSW();

  if (!needRefresh) return null;
  return (
    <div className={styles.toast} role="status">
      <span>Há uma versão nova do Leitor.</span>
      <div className={styles.actions}>
        <Button variant="ghost" onClick={() => setNeedRefresh(false)}>
          Depois
        </Button>
        <Button onClick={() => updateServiceWorker(true)}>Atualizar</Button>
      </div>
    </div>
  );
}
