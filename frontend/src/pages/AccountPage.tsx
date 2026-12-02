import { useNavigate } from 'react-router-dom';
import { useLogout, useSession } from '../features/auth/useSession';
import { useTheme, type ThemePreference } from '../hooks/useTheme';
import { Card } from '../components/Card';
import { Button } from '../components/Button';
import { Alert } from '../components/Alert';
import { Icon, type IconName } from '../components/Icon';
import { errorMessage } from '../services/api/errors';
import { PrivacySection } from '../features/auth/PrivacySection';
import { OfflineDocuments } from '../features/offline/OfflineDocuments';
import styles from './AccountPage.module.css';

const themes: { value: ThemePreference; label: string; icon: IconName }[] = [
  { value: 'system', label: 'Automático', icon: 'monitor' },
  { value: 'light', label: 'Claro', icon: 'sun' },
  { value: 'dark', label: 'Escuro', icon: 'moon' },
];

function isIosBrowser() {
  const ua = navigator.userAgent;
  const ios = /iPhone|iPad|iPod/.test(ua) || (ua.includes('Mac') && navigator.maxTouchPoints > 1);
  const standalone = window.matchMedia('(display-mode: standalone)').matches || (navigator as { standalone?: boolean }).standalone === true;
  return ios && !standalone;
}

export function AccountPage() {
  const { user } = useSession();
  const logout = useLogout();
  const navigate = useNavigate();
  const { preference, setPreference } = useTheme();

  async function signOut() {
    await logout.mutateAsync().catch(() => undefined);
    navigate('/entrar', { replace: true });
  }

  return (
    <div className={styles.page}>
      <h1>Conta</h1>

      <Card className={styles.profile}>
        <span className={styles.avatar} aria-hidden="true">
          {user?.displayName.trim().charAt(0).toUpperCase()}
        </span>
        <div className={styles.profileText}>
          <strong>{user?.displayName}</strong>
          <span>{user?.email}</span>
        </div>
      </Card>

      <Card className={styles.block}>
        <h2 id="tema">Aparência</h2>
        <div role="radiogroup" aria-labelledby="tema" className={styles.segmented}>
          {themes.map((t) => (
            <button
              key={t.value}
              type="button"
              role="radio"
              aria-checked={preference === t.value}
              className={styles.segment}
              onClick={() => setPreference(t.value)}
            >
              <Icon name={t.icon} size={18} />
              {t.label}
            </button>
          ))}
        </div>
      </Card>

      {isIosBrowser() && (
        <Card className={styles.block}>
          <h2>Instalar no iPhone</h2>
          <ol className={styles.steps}>
            <li>
              Toque em <strong>Compartilhar</strong> (o quadrado com a seta para cima) no Safari.
            </li>
            <li>
              Escolha <strong>Adicionar à Tela de Início</strong>.
            </li>
            <li>O Leitor abre em tela cheia, como um app.</li>
          </ol>
        </Card>
      )}

      <Card className={styles.block}>
        <OfflineDocuments />
      </Card>

      <PrivacySection />

      <Card className={styles.block}>
        <h2>Sessão</h2>
        {logout.isError && <Alert tone="danger">{errorMessage(logout.error)}</Alert>}
        <Button variant="danger" icon={<Icon name="logout" size={18} />} loading={logout.isPending} onClick={signOut}>
          Sair da conta
        </Button>
      </Card>
    </div>
  );
}
