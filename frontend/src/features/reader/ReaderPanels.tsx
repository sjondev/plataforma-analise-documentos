import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { PDFDocumentProxy } from 'pdfjs-dist';
import { Alert } from '../../components/Alert';
import { Button } from '../../components/Button';
import { Icon } from '../../components/Icon';
import { Spinner } from '../../components/Spinner';
import { errorMessage } from '../../services/api/errors';
import { addBookmark, deleteBookmark, getPages, listBookmarks, type DocumentPage } from '../documents/api';
import { documentKeys } from '../documents/hooks';
import { formatWhen } from '../documents/format';
import { PageCanvas } from './PdfViewer';
import styles from './ReaderPanels.module.css';

/** Miniaturas das páginas, desenhadas só quando aparecem na lista. */
export function ThumbnailsPanel({ pdf, current, onSelect }: { pdf: PDFDocumentProxy; current: number; onSelect: (page: number) => void }) {
  const [visible, setVisible] = useState<Set<number>>(() => new Set());
  const list = useRef<HTMLOListElement>(null);

  useEffect(() => {
    const observer = new IntersectionObserver(
      (entries) =>
        setVisible((v) => {
          const next = new Set(v);
          for (const e of entries) {
            const n = Number((e.target as HTMLElement).dataset.page);
            if (e.isIntersecting) next.add(n);
            else next.delete(n);
          }
          return next;
        }),
      { root: list.current, rootMargin: '300px 0px' },
    );
    list.current?.querySelectorAll('[data-page]').forEach((el) => observer.observe(el));
    list.current?.querySelector(`[data-page="${current}"]`)?.scrollIntoView({ block: 'center' });
    return () => observer.disconnect();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pdf]);

  return (
    <ol className={styles.thumbs} ref={list}>
      {Array.from({ length: pdf.numPages }, (_, i) => i + 1).map((n) => (
        <li key={n} data-page={n}>
          <button
            type="button"
            className={`${styles.thumb} ${n === current ? styles.thumbActive : ''}`}
            onClick={() => onSelect(n)}
            aria-current={n === current ? 'page' : undefined}
            aria-label={`Ir para a página ${n}`}
          >
            <span className={styles.thumbImage}>
              {visible.has(n) && <PageCanvas pdf={pdf} number={n} scale={0.18} className={styles.thumbCanvas} />}
            </span>
            <span>{n}</span>
          </button>
        </li>
      ))}
    </ol>
  );
}

const normalize = (text: string) => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

interface Match {
  page: number;
  before: string;
  match: string;
  after: string;
}

/** Busca no texto extraído de todas as páginas (sem diferenciar acentos e maiúsculas). */
export function SearchPanel({
  documentId,
  pageCount,
  onSelect,
}: {
  documentId: string;
  pageCount: number;
  onSelect: (page: number) => void;
}) {
  const [term, setTerm] = useState('');
  const [submitted, setSubmitted] = useState('');
  const pages = useQuery({
    queryKey: ['documents', 'text', documentId],
    queryFn: async () => {
      const all: DocumentPage[] = [];
      for (let from = 1; from <= pageCount; from += 50) all.push(...(await getPages(documentId, from, Math.min(pageCount, from + 49))));
      return all;
    },
    enabled: submitted.length > 0,
    staleTime: Infinity,
  });

  const matches: Match[] = [];
  const needle = normalize(submitted);
  if (needle && pages.data) {
    for (const page of pages.data) {
      if (!page.text) continue;
      const haystack = normalize(page.text);
      let at = haystack.indexOf(needle);
      while (at >= 0 && matches.length < 200) {
        matches.push({
          page: page.number,
          before: page.text.slice(Math.max(0, at - 40), at),
          match: page.text.slice(at, at + submitted.length),
          after: page.text.slice(at + submitted.length, at + submitted.length + 60),
        });
        at = haystack.indexOf(needle, at + needle.length);
      }
    }
  }

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setSubmitted(term.trim());
  };

  return (
    <div className={styles.panelBody}>
      <form onSubmit={submit} className={styles.searchForm} role="search">
        <label className={styles.searchField}>
          <Icon name="search" size={18} />
          <span className="sr-only">Buscar no documento</span>
          <input
            type="search"
            value={term}
            onChange={(e) => setTerm(e.target.value)}
            placeholder="Buscar no documento"
            autoFocus
            enterKeyHint="search"
          />
        </label>
      </form>
      {pages.isFetching && (
        <p className={styles.muted}>
          <Spinner size={16} /> Procurando…
        </p>
      )}
      {pages.isError && <Alert tone="danger">{errorMessage(pages.error)}</Alert>}
      {submitted && pages.isSuccess && (
        <p className={styles.muted} aria-live="polite">
          {matches.length === 0
            ? 'Nada encontrado.'
            : matches.length >= 200
              ? 'Mais de 200 resultados.'
              : `${matches.length} resultado(s).`}
        </p>
      )}
      <ul className={styles.results}>
        {matches.map((m, i) => (
          <li key={`${m.page}-${i}`}>
            <button type="button" className={styles.result} onClick={() => onSelect(m.page)}>
              <span className={styles.resultPage}>Página {m.page}</span>
              <span>
                …{m.before}
                <mark>{m.match}</mark>
                {m.after}…
              </span>
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}

export function BookmarksPanel({
  documentId,
  current,
  onSelect,
}: {
  documentId: string;
  current: number;
  onSelect: (page: number) => void;
}) {
  const client = useQueryClient();
  const bookmarks = useQuery({ queryKey: documentKeys.bookmarks(documentId), queryFn: () => listBookmarks(documentId) });
  const [label, setLabel] = useState('');
  const refresh = () => client.invalidateQueries({ queryKey: documentKeys.bookmarks(documentId) });
  const add = useMutation({
    mutationFn: () => addBookmark(documentId, current, label.trim() || null),
    onSuccess: () => {
      setLabel('');
      void refresh();
    },
  });
  const remove = useMutation({ mutationFn: (id: string) => deleteBookmark(documentId, id), onSuccess: () => void refresh() });

  return (
    <div className={styles.panelBody}>
      <form
        className={styles.bookmarkForm}
        onSubmit={(e) => {
          e.preventDefault();
          add.mutate();
        }}
      >
        <label className={styles.searchField}>
          <Icon name="bookmark" size={18} />
          <span className="sr-only">Nome do marcador (opcional)</span>
          <input value={label} onChange={(e) => setLabel(e.target.value)} placeholder={`Marcar a página ${current}`} maxLength={120} />
        </label>
        <Button type="submit" loading={add.isPending}>
          Marcar
        </Button>
      </form>
      {add.error && <Alert tone="danger">{errorMessage(add.error)}</Alert>}
      {bookmarks.isPending && <Spinner size={18} />}
      {bookmarks.data?.length === 0 && (
        <p className={styles.muted}>Nenhum marcador ainda. Marque páginas importantes para voltar a elas depois.</p>
      )}
      <ul className={styles.results}>
        {bookmarks.data?.map((b) => (
          <li key={b.id} className={styles.bookmark}>
            <button type="button" className={styles.result} onClick={() => onSelect(b.page)}>
              <span className={styles.resultPage}>Página {b.page}</span>
              <span>{b.label ?? 'Sem nome'}</span>
              <span className={styles.muted}>{formatWhen(b.createdAt)}</span>
            </button>
            <button
              type="button"
              className={styles.iconButton}
              aria-label={`Remover marcador da página ${b.page}`}
              onClick={() => remove.mutate(b.id)}
            >
              <Icon name="trash" size={18} />
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}
