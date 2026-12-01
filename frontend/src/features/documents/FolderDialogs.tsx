import { useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { TextField } from '../../components/TextField';
import { errorMessage } from '../../services/api/errors';
import { createFolder, deleteFolder, renameFolder, type Folder } from './api';
import { documentKeys } from './hooks';
import formStyles from './forms.module.css';

export function FolderNameDialog({ folder, onClose, onSaved }: { folder?: Folder; onClose: () => void; onSaved?: (f: Folder) => void }) {
  const client = useQueryClient();
  const [name, setName] = useState(folder?.name ?? '');
  const save = useMutation({
    mutationFn: () => (folder ? renameFolder(folder.id, name.trim()) : createFolder(name.trim())),
    onSuccess: (saved) => {
      void client.invalidateQueries({ queryKey: documentKeys.folders });
      onSaved?.(saved);
      onClose();
    },
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (name.trim()) save.mutate();
  };
  return (
    <Dialog open onClose={onClose} title={folder ? 'Renomear pasta' : 'Nova pasta'}>
      <form className={formStyles.form} onSubmit={submit}>
        <TextField label="Nome da pasta" value={name} onChange={(e) => setName(e.target.value)} maxLength={100} required autoFocus />
        {save.error && <Alert tone="danger">{errorMessage(save.error)}</Alert>}
        <div className={formStyles.actions}>
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button type="submit" loading={save.isPending} disabled={!name.trim()}>
            {folder ? 'Salvar' : 'Criar pasta'}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

export function DeleteFolderDialog({ folder, onClose, onDeleted }: { folder: Folder; onClose: () => void; onDeleted: () => void }) {
  const client = useQueryClient();
  const remove = useMutation({
    mutationFn: () => deleteFolder(folder.id),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: documentKeys.folders });
      void client.invalidateQueries({ queryKey: documentKeys.lists });
      onDeleted();
      onClose();
    },
  });
  return (
    <Dialog
      open
      onClose={onClose}
      title="Apagar pasta?"
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button variant="danger" loading={remove.isPending} onClick={() => remove.mutate()}>
            Apagar pasta
          </Button>
        </>
      }
    >
      <p>
        A pasta <strong>{folder.name}</strong> será apagada. Os documentos dela não são apagados: voltam para &quot;Sem pasta&quot;.
      </p>
      {remove.error && <Alert tone="danger">{errorMessage(remove.error)}</Alert>}
    </Dialog>
  );
}
