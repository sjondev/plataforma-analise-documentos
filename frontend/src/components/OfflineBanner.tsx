import { useOnlineStatus } from '../hooks/useOnlineStatus';
import { Icon } from './Icon';
import styles from './OfflineBanner.module.css';

/** Avisa quando não há internet: só os documentos guardados no aparelho abrem. */
export function OfflineBanner() {
  const online = useOnlineStatus();
  if (online) return null;
  return (
    <div className={styles.banner} role="status">
      <Icon name="wifiOff" size={18} />
      Você está sem internet. Só os documentos guardados no aparelho abrem; o resto precisa de conexão.
    </div>
  );
}
