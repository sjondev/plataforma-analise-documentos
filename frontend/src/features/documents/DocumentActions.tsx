import { useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Menu } from '../../components/Menu';
import { TextField } from '../../components/TextField';
import { errorMessage } from '../../services/api/errors';
import type { DocumentItem } from './api';
import { useDocumentActions, useFolders } from './hooks';
import { AssignCategoryDialog } from './CategoryDialogs';
import { useOfflineDocs, useRemoveOffline } from '../offline/hooks';
import { offlineSupported } from '../offline/offlineStore';
import { SaveOfflineDialog } from '../offline/SaveOfflineDialog';
import formStyles from './forms.module.css';

type Open = 'rename' | 'move' | 'category' | 'tags' | 'delete' | 'offline' | null;

/** Menu "⋯" de um documento, com os diálogos de cada ação. */
export function DocumentActions({ doc, afterDelete }: { doc: DocumentItem; afterDelete?: () => void }) {
  const [open, setOpen] = useState<Open>(null);
  const actions = useDocumentActions();
  const navigate = useNavigate();
  const close = () => setOpen(null);
  const offline = useOfflineDocs();
  const removeOffline = useRemoveOffline();
  const saved = offline.data?.some((d) => d.id === doc.id) ?? false;

  return (
    <>
      <Menu
        label={`Ações para ${doc.title}`}
        items={[
          { label: 'Abrir', icon: 'doc', onSelect: () => navigate(`/documentos/${doc.id}`) },
          {
            label: doc.isFavorite ? 'Tirar dos favoritos' : 'Favoritar',
            icon: 'star',
            onSelect: () => actions.favorite.mutate({ id: doc.id, isFavorite: !doc.isFavorite }),
          },
          { label: 'Renomear', icon: 'edit', onSelect: () => setOpen('rename') },
          { label: 'Mover para pasta', icon: 'folder', onSelect: () => setOpen('move') },
          { label: 'Categoria', icon: 'grid', onSelect: () => setOpen('category') },
          { label: 'Etiquetas', icon: 'tag', onSelect: () => setOpen('tags') },
          {
            label: saved ? 'Remover do aparelho' : 'Guardar no aparelho',
            icon: 'download',
            hidden: !offlineSupported() || doc.status !== 'Ready',
            onSelect: () => (saved ? removeOffline.mutate(doc.id) : setOpen('offline')),
          },
          {
            label: 'Tentar processar de novo',
            icon: 'refresh',
            hidden: doc.status !== 'Failed',
            onSelect: () => actions.reprocess.mutate(doc.id),
          },
          { label: 'Excluir', icon: 'trash', danger: true, onSelect: () => setOpen('delete') },
        ]}
      />
      {open === 'rename' && <RenameDialog doc={doc} onClose={close} />}
      {open === 'move' && <MoveDialog doc={doc} onClose={close} />}
      {open === 'category' && <AssignCategoryDialog doc={doc} onClose={close} />}
      {open === 'tags' && <TagsDialog doc={doc} onClose={close} />}
      {open === 'delete' && <DeleteDialog doc={doc} onClose={close} afterDelete={afterDelete} />}
      {open === 'offline' && <SaveOfflineDialog doc={doc} onClose={close} />}
    </>
  );
}

function RenameDialog({ doc, onClose }: { doc: DocumentItem; onClose: () => void }) {
  const { rename } = useDocumentActions();
  const [title, setTitle] = useState(doc.title);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!title.trim()) return;
    rename.mutate({ id: doc.id, title: title.trim() }, { onSuccess: onClose });
  };
  return (
    <Dialog open onClose={onClose} title="Renomear documento">
      <form className={formStyles.form} onSubmit={submit}>
        <TextField label="Título" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} required autoFocus />
        {rename.error && <Alert tone="danger">{errorMessage(rename.error)}</Alert>}
        <div className={formStyles.actions}>
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button type="submit" loading={rename.isPending} disabled={!title.trim()}>
            Salvar
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function MoveDialog({ doc, onClose }: { doc: DocumentItem; onClose: () => void }) {
  const { move } = useDocumentActions();
  const folders = useFolders();
  const [folderId, setFolderId] = useState<string>(doc.folderId ?? '');
  const submit = (e: FormEvent) => {
    e.preventDefault();
    move.mutate({ id: doc.id, folderId: folderId || null }, { onSuccess: onClose });
  };
  return (
    <Dialog open onClose={onClose} title="Mover para pasta">
      <form className={formStyles.form} onSubmit={submit}>
        <label className={formStyles.label} htmlFor="move-folder">
          Pasta
        </label>
        <select id="move-folder" className={formStyles.select} value={folderId} onChange={(e) => setFolderId(e.target.value)}>
          <option value="">Sem pasta</option>
          {folders.data?.map((folder) => (
            <option key={folder.id} value={folder.id}>
              {folder.name}
            </option>
          ))}
        </select>
        {folders.data?.length === 0 && <p className={formStyles.hint}>Você ainda não tem pastas. Crie uma na tela Biblioteca.</p>}
        {move.error && <Alert tone="danger">{errorMessage(move.error)}</Alert>}
        <div className={formStyles.actions}>
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button type="submit" loading={move.isPending}>
            Mover
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function TagsDialog({ doc, onClose }: { doc: DocumentItem; onClose: () => void }) {
  const { tags } = useDocumentActions();
  const [value, setValue] = useState(doc.tags.join(', '));
  const parsed = value
    .split(',')
    .map((t) => t.trim())
    .filter(Boolean);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    tags.mutate({ id: doc.id, tags: parsed }, { onSuccess: onClose });
  };
  return (
    <Dialog open onClose={onClose} title="Etiquetas">
      <form className={formStyles.form} onSubmit={submit}>
        <TextField
          label="Etiquetas"
          value={value}
          onChange={(e) => setValue(e.target.value)}
          hint="Separe por vírgula. Ex.: faculdade, prova, resumo"
          autoFocus
        />
        {tags.error && <Alert tone="danger">{errorMessage(tags.error)}</Alert>}
        <div className={formStyles.actions}>
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button type="submit" loading={tags.isPending}>
            Salvar
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function DeleteDialog({ doc, onClose, afterDelete }: { doc: DocumentItem; onClose: () => void; afterDelete?: () => void }) {
  const { remove } = useDocumentActions();
  return (
    <Dialog
      open
      onClose={onClose}
      title="Excluir documento?"
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button
            variant="danger"
            loading={remove.isPending}
            onClick={() =>
              remove.mutate(doc.id, {
                onSuccess: () => {
                  onClose();
                  afterDelete?.();
                },
              })
            }
          >
            Excluir
          </Button>
        </>
      }
    >
      <p>
        <strong>{doc.title}</strong> será apagado de vez, junto com o texto extraído, marcadores, progresso de leitura, destaques,
        flashcards, questionários, análises e comparações que o usam. Isso não pode ser desfeito.
      </p>
      {remove.error && <Alert tone="danger">{errorMessage(remove.error)}</Alert>}
    </Dialog>
  );
}
