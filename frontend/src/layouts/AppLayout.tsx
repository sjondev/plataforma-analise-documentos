import { NavLink, Outlet } from 'react-router-dom';
import { Icon, type IconName } from '../components/Icon';
import { Logo } from '../components/Logo';
import { useSession } from '../features/auth/useSession';
import styles from './AppLayout.module.css';

const nav: { to: string; label: string; icon: IconName }[] = [
  { to: '/', label: 'Início', icon: 'home' },
  { to: '/biblioteca', label: 'Biblioteca', icon: 'library' },
  { to: '/estudar', label: 'Estudar', icon: 'cards' },
  { to: '/comparar', label: 'Comparar', icon: 'compare' },
  { to: '/conta', label: 'Conta', icon: 'user' },
];

/**
 * Celular: conteúdo em tela cheia e barra de abas embaixo (alcance do polegar).
 * Desktop: barra lateral fixa. Respeita as áreas seguras do iPhone (notch e barra de gestos).
 */
export function AppLayout() {
  const { user } = useSession();
  return (
    <div className={styles.shell}>
      <aside className={styles.sidebar}>
        <div className={styles.brand}>
          <Logo size={30} />
          <span>Leitor</span>
        </div>
        <nav aria-label="Principal" className={styles.sideNav}>
          {nav.map((item) => (
            <NavLink key={item.to} to={item.to} end className={({ isActive }) => `${styles.sideLink} ${isActive ? styles.active : ''}`}>
              <Icon name={item.icon} />
              {item.label}
            </NavLink>
          ))}
        </nav>
        {user && (
          <div className={styles.account}>
            <span className={styles.avatar} aria-hidden="true">
              {user.displayName.trim().charAt(0).toUpperCase()}
            </span>
            <span className={styles.accountText}>
              <strong>{user.displayName}</strong>
              <span>{user.email}</span>
            </span>
          </div>
        )}
      </aside>

      <main className={styles.content}>
        <Outlet />
      </main>

      <nav aria-label="Principal" className={styles.tabbar}>
        {nav.map((item) => (
          <NavLink key={item.to} to={item.to} end className={({ isActive }) => `${styles.tab} ${isActive ? styles.active : ''}`}>
            <Icon name={item.icon} size={22} />
            <span>{item.label}</span>
          </NavLink>
        ))}
      </nav>
    </div>
  );
}
