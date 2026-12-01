import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import { useSession } from './useSession';
import { FullPageLoader } from '../../components/FullPageLoader';
import { ConnectionError } from '../../components/ConnectionError';

/** Só mostra o conteúdo para quem está logado; senão leva ao login e volta depois. */
export function RequireAuth({ children }: { children: ReactNode }) {
  const { user, isLoading, error, refetch } = useSession();
  const location = useLocation();
  if (isLoading) return <FullPageLoader />;
  if (error) return <ConnectionError onRetry={() => refetch()} />;
  if (!user) return <Navigate to="/entrar" replace state={{ from: location.pathname }} />;
  return children;
}

/** Telas de login/cadastro: quem já está logado vai direto para o início. */
export function RedirectIfAuthenticated({ children }: { children: ReactNode }) {
  const { user, isLoading } = useSession();
  if (isLoading) return <FullPageLoader />;
  if (user) return <Navigate to="/" replace />;
  return children;
}
