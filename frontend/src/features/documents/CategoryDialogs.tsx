import { useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Icon } from '../../components/Icon';
import { TextField } from '../../components/TextField';
import { errorMessage } from '../../services/api/errors';
import { createCategory, deleteCategory, updateCategory, type Category, type CategoryColor, type DocumentItem } from './api';
import { CATEGORY_COLORS, categoryColor } from './categoryColors';
import { documentKeys, useCategories, useDocumentActions } from './hooks';
import formStyles from './forms.module.css';

export function CategoryDot({ color }: { color: string }) {
  return (
    <span
      aria-hidden="true"
      style={{ display: 'inline-block', width: 10, height: 10, borderRadius: 999, background: categoryColor(color), flex: 'none' }}
    />
  );
}

/** Criar, renomear, mudar a cor e apagar categorias. */
export function CategoriesDialog({ onClose }: { onClose: () => void }) {
  const client = useQueryClient();
  const categories = useCategories();
  const [editing, setEditing] = useState<Category | null>(null);
  const [name, setName] = useState('');
  const [color, setColor] = useState<CategoryColor>('blue');
  const refresh = () => {
    void client.invalidateQueries({ queryKey: documentKeys.categories });
    void client.invalidateQueries({ queryKey: documentKeys.lists });
  };
  const save = useMutation({
    mutationFn: () => (editing ? updateCategory(editing.id, name.trim(), color) : createCategory(name.trim(), color)),
    onSuccess: () => {
      refresh();
      setEditing(null);
      setName('');
    },
  });
  const remove = useMutation({ mutationFn: (id: string) => deleteCategory(id), onSuccess: refresh });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (name.trim()) save.mutate();
  };

  return (
    <Dialog open onClose={onClose} title="Categorias">
      <form className={formStyles.form} onSubmit={submit}>
        <TextField
          label={editing ? `Renomear "${editing.name}"` : 'Nova categoria'}
          value={name}
          onChange={(e) => setName(e.target.value)}
          maxLength={60}
          placeholder="Ex.: Contratos, Faculdade, Relatórios"
        />
        <ColorChoice value={color} onChange={setColor} />
        {save.isError && <Alert tone="danger">{errorMessage(save.error)}</Alert>}
        <div className={formStyles.actions}>
          {editing && (
            <Button
              type="button"
              variant="secondary"
              onClick={() => {
                setEditing(null);
                setName('');
              }}
            >
              Cancelar edição
            </Button>
          )}
          <Button type="submit" loading={save.isPending} disabled={!name.trim()}>
            {editing ? 'Salvar' : 'Criar categoria'}
          </Button>
        </div>
      </form>
      <ul style={{ listStyle: 'none', margin: 'var(--space-4) 0 0', padding: 0, display: 'grid', gap: 'var(--space-2)' }}>
        {categories.data?.map((c) => (
          <li key={c.id} style={{ display: 'flex', alignItems: 'center', gap: 'var(--space-2)' }}>
            <CategoryDot color={c.color} />
            <span style={{ flex: 1, minWidth: 0, overflowWrap: 'anywhere' }}>
              {c.name} <span className={formStyles.hint}>({c.documentCount})</span>
            </span>
            <Button
              variant="ghost"
              aria-label={`Editar ${c.name}`}
              icon={<Icon name="edit" size={16} />}
              onClick={() => {
                setEditing(c);
                setName(c.name);
                setColor(c.color as CategoryColor);
              }}
            >
              <span className="sr-only">Editar</span>
            </Button>
            <Button
              variant="ghost"
              aria-label={`Apagar ${c.name}`}
              icon={<Icon name="trash" size={16} />}
              loading={remove.isPending && remove.variables === c.id}
              onClick={() => remove.mutate(c.id)}
            >
              <span className="sr-only">Apagar</span>
            </Button>
          </li>
        ))}
      </ul>
      {categories.data?.length === 0 && <p className={formStyles.hint}>Nenhuma categoria ainda.</p>}
      {remove.isError && <Alert tone="danger">{errorMessage(remove.error)}</Alert>}
      <p className={formStyles.hint}>Apagar uma categoria não apaga documentos: eles só ficam sem categoria.</p>
    </Dialog>
  );
}

function ColorChoice({ value, onChange }: { value: CategoryColor; onChange: (c: CategoryColor) => void }) {
  return (
    <div role="radiogroup" aria-label="Cor" style={{ display: 'flex', flexWrap: 'wrap', gap: 'var(--space-2)' }}>
      {CATEGORY_COLORS.map((c) => (
        <button
          key={c.id}
          type="button"
          role="radio"
          aria-checked={value === c.id}
          aria-label={c.label}
          title={c.label}
          onClick={() => onChange(c.id)}
          style={{
            width: 32,
            height: 32,
            borderRadius: 999,
            background: c.value,
            border: value === c.id ? '3px solid var(--text)' : '3px solid transparent',
            cursor: 'pointer',
          }}
        />
      ))}
    </div>
  );
}

/** Escolher a categoria de um documento. */
export function AssignCategoryDialog({ doc, onClose }: { doc: DocumentItem; onClose: () => void }) {
  const { category } = useDocumentActions();
  const categories = useCategories();
  const [value, setValue] = useState(doc.categoryId ?? '');
  const [managing, setManaging] = useState(false);
  const submit = (e: FormEvent) => {
    e.preventDefault();
    category.mutate({ id: doc.id, categoryId: value || null }, { onSuccess: onClose });
  };
  if (managing) return <CategoriesDialog onClose={() => setManaging(false)} />;
  return (
    <Dialog open onClose={onClose} title="Categoria">
      <form className={formStyles.form} onSubmit={submit}>
        <label className={formStyles.label} htmlFor="doc-category">
          Categoria
        </label>
        <select id="doc-category" className={formStyles.select} value={value} onChange={(e) => setValue(e.target.value)}>
          <option value="">Sem categoria</option>
          {categories.data?.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        <button
          type="button"
          className={formStyles.hint}
          style={{ justifySelf: 'start', background: 'none', border: 0, padding: 0, color: 'var(--accent)', cursor: 'pointer' }}
          onClick={() => setManaging(true)}
        >
          Criar ou editar categorias
        </button>
        {category.error && <Alert tone="danger">{errorMessage(category.error)}</Alert>}
        <div className={formStyles.actions}>
          <Button type="button" variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button type="submit" loading={category.isPending}>
            Salvar
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
