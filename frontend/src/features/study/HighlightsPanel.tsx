import { useState, type CSSProperties } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Dialog } from '../../components/Dialog';
import { Icon } from '../../components/Icon';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import * as study from './api';
import type { Highlight, HighlightColor } from './api';
import { HIGHLIGHT_COLORS, highlightSolid } from './colors';
import { studyKeys, useHighlights } from './hooks';
import styles from './Study.module.css';

/** Painel do leitor com os destaques e anotações do documento, em ordem de página. */
export function HighlightsPanel({
  documentId,
  current,
  onSelect,
}: {
  documentId: string;
  current: number;
  onSelect: (page: number) => void;
}) {
  const highlights = useHighlights(documentId);
  const [editing, setEditing] = useState<Highlight | 'new' | null>(null);

  return (
    <div className={styles.section}>
      <p className={styles.small}>Selecione um trecho no PDF para destacar. Para anotar a página inteira, use o botão abaixo.</p>
      <Button variant="secondary" icon={<Icon name="note" size={16} />} onClick={() => setEditing('new')}>
        Anotar a página {current}
      </Button>
      {highlights.isPending && <Spinner size={18} label="Carregando destaques" />}
      {highlights.isError && <Alert tone="danger">{errorMessage(highlights.error)}</Alert>}
      {highlights.data?.length === 0 && <p className={styles.muted}>Nenhum destaque ou anotação ainda.</p>}
      <ul className={styles.list}>
        {highlights.data?.map((h) => (
          <li key={h.id} className={styles.item}>
            <div className={styles.itemHead}>
              <button type="button" className={styles.itemButton} onClick={() => onSelect(h.page)}>
                <span className={styles.small}>Página {h.page}</span>
                {h.quote && (
                  <blockquote className={styles.quote} style={{ '--hl': highlightSolid(h.color) } as CSSProperties}>
                    {h.quote}
                  </blockquote>
                )}
                {h.note && <span>{h.note}</span>}
              </button>
              <Button variant="ghost" aria-label="Editar anotação" icon={<Icon name="edit" size={16} />} onClick={() => setEditing(h)}>
                <span className="sr-only">Editar</span>
              </Button>
            </div>
          </li>
        ))}
      </ul>
      {editing && (
        <HighlightDialog
          documentId={documentId}
          highlight={editing === 'new' ? null : editing}
          newPage={current}
          onClose={() => setEditing(null)}
        />
      )}
    </div>
  );
}

/** Criar anotação de página, ou editar cor/anotação (e apagar) um destaque existente. */
export function HighlightDialog({
  documentId,
  highlight,
  newPage,
  selection,
  onClose,
  onSaved,
}: {
  documentId: string;
  highlight: Highlight | null;
  newPage?: number;
  selection?: { page: number; rects: study.HighlightRect[]; quote: string };
  onClose: () => void;
  onSaved?: () => void;
}) {
  const client = useQueryClient();
  const [color, setColor] = useState<HighlightColor>((highlight?.color as HighlightColor) ?? 'yellow');
  const [note, setNote] = useState(highlight?.note ?? '');
  const refresh = () => {
    void client.invalidateQueries({ queryKey: studyKeys.highlights(documentId) });
    void client.invalidateQueries({ queryKey: studyKeys.dashboard });
  };
  const save = useMutation({
    mutationFn: () => {
      if (highlight) return study.updateHighlight(documentId, highlight.id, { color, note: note.trim() || null });
      return study.createHighlight(documentId, {
        page: selection?.page ?? newPage ?? 1,
        rects: selection?.rects ?? null,
        quote: selection?.quote ?? null,
        color,
        note: note.trim() || null,
      });
    },
    onSuccess: () => {
      refresh();
      onSaved?.();
      onClose();
    },
  });
  const remove = useMutation({
    mutationFn: () => study.deleteHighlight(documentId, highlight!.id),
    onSuccess: () => {
      refresh();
      onClose();
    },
  });
  const pageNote = !selection && (!highlight || highlight.rects.length === 0);
  const quote = selection?.quote ?? highlight?.quote;

  return (
    <Dialog
      open
      onClose={onClose}
      title={highlight ? 'Editar destaque' : selection ? 'Destacar e anotar' : `Anotar a página ${newPage}`}
      footer={
        <>
          {highlight && (
            <Button variant="danger" loading={remove.isPending} onClick={() => remove.mutate()}>
              Apagar
            </Button>
          )}
          <Button variant="secondary" onClick={onClose}>
            Cancelar
          </Button>
          <Button loading={save.isPending} disabled={pageNote && !note.trim()} onClick={() => save.mutate()}>
            Salvar
          </Button>
        </>
      }
    >
      <div className={styles.form} style={{ border: 0, padding: 0 }}>
        {quote && (
          <blockquote className={styles.quote} style={{ '--hl': highlightSolid(color) } as CSSProperties}>
            {quote}
          </blockquote>
        )}
        {!pageNote && <ColorPicker value={color} onChange={setColor} />}
        <label>
          <span className={styles.small}>{pageNote ? 'Anotação' : 'Anotação (opcional)'}</span>
          <textarea className={styles.textarea} value={note} maxLength={4000} autoFocus onChange={(e) => setNote(e.target.value)} />
        </label>
        {(save.isError || remove.isError) && <Alert tone="danger">{errorMessage(save.error ?? remove.error)}</Alert>}
      </div>
    </Dialog>
  );
}

export function ColorPicker({ value, onChange }: { value: HighlightColor; onChange: (c: HighlightColor) => void }) {
  return (
    <div className={styles.swatches} role="group" aria-label="Cor do destaque">
      {HIGHLIGHT_COLORS.map((c) => (
        <button
          key={c.id}
          type="button"
          className={styles.swatch}
          style={{ background: c.solid }}
          aria-label={c.label}
          title={c.label}
          aria-pressed={value === c.id}
          onClick={() => onChange(c.id)}
        />
      ))}
    </div>
  );
}
