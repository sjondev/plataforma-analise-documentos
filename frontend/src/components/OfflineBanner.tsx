import { useOnlineStatus } from '../hooks/useOnlineStatus';
import { Icon } from './Icon';
import styles from './OfflineBanner.module.css';

/** Avisa quando não há internet: login e dados precisam de conexão. */
export function OfflineBanner() {
  const online = useOnlineStatus();
  if (online) return null;
  return (
    <div className={styles.banner} role="status">
      <Icon name="wifiOff" size={18} />
      Você está sem internet. Entrar na conta e carregar dados precisa de conexão.
    </div>
  );
}
