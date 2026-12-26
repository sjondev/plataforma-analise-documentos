import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSession } from '../auth/useSession';
import { getPages, type DocumentItem } from '../documents/api';
import { listOffline, offlineSupported, removeOffline, saveOffline } from './offlineStore';

export const offlineKey = (userId: string) => ['offline', userId] as const;

/** Documentos guardados no aparelho pela conta atual. */
export function useOfflineDocs() {
  const { user } = useSession();
  return useQuery({
    queryKey: offlineKey(user?.id ?? ''),
    queryFn: () => listOffline(user!.id),
    enabled: !!user && offlineSupported(),
    staleTime: Infinity,
    networkMode: 'always',
  });
}

export function useSaveOffline(onProgress?: (percent: number) => void) {
  const { user } = useSession();
  const client = useQueryClient();
  return useMutation({
    mutationFn: (doc: DocumentItem) => saveOffline(user!, doc, (from, to) => getPages(doc.id, from, to), onProgress),
    onSuccess: () => client.invalidateQueries({ queryKey: offlineKey(user?.id ?? '') }),
  });
}

export function useRemoveOffline() {
  const { user } = useSession();
  const client = useQueryClient();
  return useMutation({
    mutationFn: removeOffline,
    networkMode: 'always',
    onSuccess: () => client.invalidateQueries({ queryKey: offlineKey(user?.id ?? '') }),
  });
}
