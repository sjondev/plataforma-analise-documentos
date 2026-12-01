import { useEffect } from 'react';
import { Outlet } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { documentKeys } from './hooks';
import { useDocumentRealtime } from './realtime';
import { uploads } from './upload';

/** Tudo que roda enquanto a pessoa está logada, em qualquer tela: tempo real e atualização após envios. */
export function AuthenticatedShell() {
  const client = useQueryClient();
  useDocumentRealtime(true);

  useEffect(() => {
    uploads.setOnUploaded(() => {
      void client.invalidateQueries({ queryKey: documentKeys.lists });
      void client.invalidateQueries({ queryKey: documentKeys.folders });
    });
    return () => uploads.setOnUploaded(null);
  }, [client]);

  return <Outlet />;
}
