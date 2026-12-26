import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { errorMessage } from '../../services/api/errors';
import type { TextSelection } from '../reader/selection';
import { createHighlight, type HighlightColor } from './api';
import { HIGHLIGHT_COLORS } from './colors';
import { HighlightDialog } from './HighlightsPanel';
import { studyKeys } from './hooks';
import styles from './SelectionBar.module.css';

/** Barra que aparece ao selecionar texto no PDF: destacar numa cor (um toque) ou destacar com anotação. */
export function SelectionBar({ documentId, selection, onDone }: { documentId: string; selection: TextSelection; onDone: () => void }) {
  const client = useQueryClient();
  const [annotating, setAnnotating] = useState(false);
  const finish = () => {
    window.getSelection()?.removeAllRanges();
    onDone();
  };
  const save = useMutation({
    mutationFn: (color: HighlightColor) => createHighlight(documentId, { ...selection, color, note: null }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: studyKeys.highlights(documentId) });
      finish();
    },
  });

  return (
    <div className={styles.bar} role="toolbar" aria-label="Destacar o trecho selecionado">
      <span className={styles.label}>Destacar</span>
      {HIGHLIGHT_COLORS.map((c) => (
        <button
          key={c.id}
          type="button"
          className={styles.swatch}
          style={{ background: c.solid }}
          aria-label={`Destacar em ${c.label.toLowerCase()}`}
          title={c.label}
          disabled={save.isPending}
          onClick={() => save.mutate(c.id)}
        />
      ))}
      <Button variant="secondary" icon={<Icon name="note" size={16} />} onClick={() => setAnnotating(true)}>
        Anotar
      </Button>
      <button type="button" className={styles.close} aria-label="Cancelar" onClick={finish}>
        <Icon name="x" size={18} />
      </button>
      {save.isError && (
        <span className={styles.error} role="alert">
          {errorMessage(save.error)}
        </span>
      )}
      {annotating && (
        <HighlightDialog
          documentId={documentId}
          highlight={null}
          selection={selection}
          onClose={() => setAnnotating(false)}
          onSaved={finish}
        />
      )}
    </div>
  );
}
