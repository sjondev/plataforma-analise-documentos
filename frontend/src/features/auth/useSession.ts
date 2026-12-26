import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { getCurrentUser, login, logout } from './api';
import { clearOffline } from '../offline/offlineStore';
import { forgetConfidentialTerm } from '../confidential/api';

export const sessionKey = ['session'] as const;

export function useSession() {
  const query = useQuery({ queryKey: sessionKey, queryFn: getCurrentUser, staleTime: 5 * 60_000, retry: 1 });
  return { user: query.data ?? null, isLoading: query.isPending, error: query.error, refetch: query.refetch };
}

export function useLogin() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: login,
    onSuccess: (user) => client.setQueryData(sessionKey, user),
  });
}

export function useLogout() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: logout,
    onSettled: () => {
      // Limpa tudo que era da conta (nada de dados de outra pessoa aparecendo depois), inclusive o que foi
      // guardado no aparelho para ler sem internet.
      client.clear();
      void clearOffline();
      forgetConfidentialTerm();
      client.setQueryData(sessionKey, null);
    },
  });
}
