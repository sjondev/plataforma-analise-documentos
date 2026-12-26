import { useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useWindowVirtualizer } from '@tanstack/react-virtual';
import { Alert } from '../components/Alert';
import { Button } from '../components/Button';
import { EmptyState } from '../components/EmptyState';
import { Icon } from '../components/Icon';
import { Menu } from '../components/Menu';
import { Skeleton } from '../components/Skeleton';
import { DocumentRow } from '../features/documents/DocumentRow';
import { DeleteFolderDialog, FolderNameDialog } from '../features/documents/FolderDialogs';
import { UploadButton } from '../features/documents/UploadButton';
import { UploadTray } from '../features/documents/UploadTray';
import type { DocumentListQuery } from '../features/documents/api';
import { CategoriesDialog, CategoryDot } from '../features/documents/CategoryDialogs';
import { ContentSearchResults } from '../features/documents/ContentSearchResults';
import { useCategories, useDocumentList, useFolders, useTags } from '../features/documents/hooks';
import { uploads } from '../features/documents/upload';
import { QuickListenProvider } from '../features/reader/QuickListen';
import { useLibraryAudiosLive } from '../features/audio/libraryAudio';
import { OfflineDocuments } from '../features/offline/OfflineDocuments';
import { useDebounced } from '../hooks/useDebounced';
import { errorMessage } from '../services/api/errors';
import styles from './LibraryPage.module.css';

const sorts: { value: NonNullable<DocumentListQuery['Sort']>; label: string }[] = [
  { value: 'Recent', label: 'Modificados recentemente' },
  { value: 'LastOpened', label: 'Abertos recentemente' },
  { value: 'Created', label: 'Enviados recentemente' },
  { value: 'Title', label: 'Nome (A–Z)' },
  { value: 'Size', label: 'Maiores primeiro' },
];

/**
 * Biblioteca: busca (título e texto das páginas, com os trechos encontrados), filtros por pasta, categoria, etiqueta e favoritos, ordenação
 * e lista virtualizada com carregamento contínuo. Os filtros ficam na URL (voltar mantém a tela).
 */
export function LibraryPage() {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const [search, setSearch] = useState(params.get('q') ?? '');
  const debouncedSearch = useDebounced(search.trim());
  const folder = params.get('pasta'); // id, "sem" ou null
  const tag = params.get('etiqueta');
  const category = params.get('categoria'); // id, "sem" ou null
  const favorites = params.get('favoritos') === '1';
  const sort = (params.get('ordem') as DocumentListQuery['Sort']) ?? 'Recent';
  // Botão "Baixar áudio" das linhas: andamento em tempo real e download automático quando fica pronto.
  useLibraryAudiosLive();

  const setParam = (key: string, value: string | null) =>
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        if (value) next.set(key, value);
        else next.delete(key);
        return next;
      },
      { replace: true },
    );

  useEffect(() => setParam('q', debouncedSearch || null), [debouncedSearch]); // eslint-disable-line react-hooks/exhaustive-deps

  const query = useMemo<Omit<DocumentListQuery, 'Page' | 'PageSize'>>(
    () => ({
      Search: debouncedSearch || undefined,
      FolderId: folder && folder !== 'sem' ? folder : undefined,
      Unfiled: folder === 'sem' ? true : undefined,
      CategoryId: category && category !== 'sem' ? category : undefined,
      Uncategorized: category === 'sem' ? true : undefined,
      Tag: tag ?? undefined,
      Favorite: favorites ? true : undefined,
      Sort: sort,
    }),
    [debouncedSearch, folder, category, tag, favorites, sort],
  );

  const list = useDocumentList(query);
  const folders = useFolders();
  const tags = useTags();
  const categories = useCategories();
  const [categoriesOpen, setCategoriesOpen] = useState(false);
  const items = useMemo(() => list.data?.pages.flatMap((p) => p.items) ?? [], [list.data]);
  const total = list.data?.pages[0]?.totalCount ?? 0;
  // Pasta escolhida sozinha não conta como filtro: mostra "Pasta vazia" em vez de "Nada encontrado".
  const filtered = Boolean(debouncedSearch || tag || favorites || folder === 'sem' || category);
  const currentFolder = folders.data?.find((f) => f.id === folder);

  const [folderDialog, setFolderDialog] = useState<'new' | 'rename' | 'delete' | null>(null);
  const [dragging, setDragging] = useState(false);

  const listRef = useRef<HTMLDivElement>(null);
  const virtualizer = useWindowVirtualizer({
    count: items.length,
    estimateSize: () => 84,
    overscan: 8,
    scrollMargin: listRef.current?.offsetTop ?? 0,
  });
  const virtualItems = virtualizer.getVirtualItems();
  const last = virtualItems[virtualItems.length - 1];

  useEffect(() => {
    if (last && last.index >= items.length - 5 && list.hasNextPage && !list.isFetchingNextPage) void list.fetchNextPage();
  }, [last, items.length, list]);

  const onDrop = (e: DragEvent) => {
    e.preventDefault();
    setDragging(false);
    if (e.dataTransfer.files.length) uploads.add(e.dataTransfer.files, currentFolder?.id ?? null);
  };

  return (
    <div
      className={`${styles.page} ${dragging ? styles.dragging : ''}`}
      onDragOver={(e) => {
        if (e.dataTransfer.types.includes('Files')) {
          e.preventDefault();
          setDragging(true);
        }
      }}
      onDragLeave={(e) => e.currentTarget === e.target && setDragging(false)}
      onDrop={onDrop}
    >
      <QuickListenProvider>
        <header className={styles.header}>
          <div>
            <h1>Biblioteca</h1>
            <p className={styles.subtitle}>{list.isSuccess ? (total === 1 ? '1 documento' : `${total} documentos`) : ' '}</p>
          </div>
          <div className={styles.headerActions}>
            <Button
              variant="ghost"
              icon={<Icon name="lock" size={18} />}
              onClick={() => navigate('/sigiloso')}
              title="Ler e ouvir um PDF sem enviar ao servidor"
            >
              Modo sigiloso
            </Button>
            <UploadButton folderId={currentFolder?.id ?? null} />
          </div>
        </header>

        <UploadTray />

        <div className={styles.toolbar}>
          <label className={styles.search}>
            <Icon name="search" size={18} />
            <span className="sr-only">Buscar</span>
            <input
              type="search"
              placeholder="Buscar no título ou no texto"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              enterKeyHint="search"
            />
          </label>
          <label className={styles.sort}>
            <span className="sr-only">Ordenar por</span>
            <select value={sort} onChange={(e) => setParam('ordem', e.target.value === 'Recent' ? null : e.target.value)}>
              {sorts.map((s) => (
                <option key={s.value} value={s.value}>
                  {s.label}
                </option>
              ))}
            </select>
          </label>
        </div>

        <nav className={styles.chips} aria-label="Filtros">
          <Chip
            active={!folder && !favorites && !tag && !category}
            onClick={() => setParams(debouncedSearch ? { q: debouncedSearch } : {}, { replace: true })}
          >
            Todos
          </Chip>
          <Chip active={favorites} onClick={() => setParam('favoritos', favorites ? null : '1')}>
            <Icon name="star" size={14} filled={favorites} /> Favoritos
          </Chip>
          <Chip active={folder === 'sem'} onClick={() => setParam('pasta', folder === 'sem' ? null : 'sem')}>
            Sem pasta
          </Chip>
          {folders.data?.map((f) => (
            <Chip key={f.id} active={folder === f.id} onClick={() => setParam('pasta', folder === f.id ? null : f.id)}>
              <Icon name="folder" size={14} /> {f.name}
              <span className={styles.count}>{f.documentCount}</span>
            </Chip>
          ))}
          {tags.data?.map((t) => (
            <Chip key={t.id} active={tag === t.name} onClick={() => setParam('etiqueta', tag === t.name ? null : t.name)}>
              <Icon name="tag" size={14} /> {t.name}
            </Chip>
          ))}
          <button type="button" className={styles.newFolder} onClick={() => setFolderDialog('new')}>
            <Icon name="plus" size={14} /> Nova pasta
          </button>
        </nav>

        <nav className={styles.chips} aria-label="Categorias">
          {categories.data?.map((c) => (
            <Chip key={c.id} active={category === c.id} onClick={() => setParam('categoria', category === c.id ? null : c.id)}>
              <CategoryDot color={c.color} /> {c.name}
              <span className={styles.count}>{c.documentCount}</span>
            </Chip>
          ))}
          {(categories.data?.length ?? 0) > 0 && (
            <Chip active={category === 'sem'} onClick={() => setParam('categoria', category === 'sem' ? null : 'sem')}>
              Sem categoria
            </Chip>
          )}
          <button type="button" className={styles.newFolder} onClick={() => setCategoriesOpen(true)}>
            <Icon name={categories.data?.length ? 'edit' : 'plus'} size={14} /> {categories.data?.length ? 'Categorias' : 'Nova categoria'}
          </button>
        </nav>

        {debouncedSearch.length >= 2 && <ContentSearchResults query={debouncedSearch} />}

        {currentFolder && (
          <div className={styles.folderBar}>
            <span>
              <Icon name="folder" size={18} /> <strong>{currentFolder.name}</strong>
            </span>
            <Menu
              label={`Ações da pasta ${currentFolder.name}`}
              items={[
                { label: 'Renomear pasta', icon: 'edit', onSelect: () => setFolderDialog('rename') },
                { label: 'Apagar pasta', icon: 'trash', danger: true, onSelect: () => setFolderDialog('delete') },
              ]}
            />
          </div>
        )}

        {list.isPending && <ListSkeleton />}

        {list.isError && (
          <>
            <Alert tone="danger" title="Não foi possível carregar a biblioteca">
              {errorMessage(list.error)}{' '}
              <Button variant="secondary" onClick={() => void list.refetch()}>
                Tentar de novo
              </Button>
            </Alert>
            <OfflineDocuments compact />
          </>
        )}

        {list.isSuccess &&
          items.length === 0 &&
          (filtered ? (
            <EmptyState icon={<Icon name="search" size={26} />} title="Nada encontrado">
              Nenhum documento combina com a busca ou os filtros. Tente outras palavras ou limpe os filtros.
            </EmptyState>
          ) : (
            <EmptyState
              icon={<Icon name="doc" size={26} />}
              title={currentFolder ? 'Pasta vazia' : 'Sua biblioteca está vazia'}
              action={<UploadButton folderId={currentFolder?.id ?? null} />}
            >
              Envie um PDF para ler, ouvir e organizar. No computador, você também pode arrastar o arquivo para esta tela.
            </EmptyState>
          ))}

        {items.length > 0 && (
          <div ref={listRef} className={styles.list} style={{ height: virtualizer.getTotalSize() }}>
            {virtualItems.map((row) => {
              const doc = items[row.index]!;
              return (
                <div
                  key={doc.id}
                  data-index={row.index}
                  ref={virtualizer.measureElement}
                  className={styles.virtualRow}
                  style={{ transform: `translateY(${row.start - virtualizer.options.scrollMargin}px)` }}
                >
                  <DocumentRow doc={doc} />
                </div>
              );
            })}
          </div>
        )}
        {list.isFetchingNextPage && <ListSkeleton rows={2} />}

        {dragging && (
          <div className={styles.dropHint} aria-hidden="true">
            <Icon name="upload" size={32} />
            Solte os PDFs para enviar
          </div>
        )}

        {categoriesOpen && <CategoriesDialog onClose={() => setCategoriesOpen(false)} />}
        {folderDialog === 'new' && <FolderNameDialog onClose={() => setFolderDialog(null)} onSaved={(f) => setParam('pasta', f.id)} />}
        {folderDialog === 'rename' && currentFolder && <FolderNameDialog folder={currentFolder} onClose={() => setFolderDialog(null)} />}
        {folderDialog === 'delete' && currentFolder && (
          <DeleteFolderDialog folder={currentFolder} onClose={() => setFolderDialog(null)} onDeleted={() => setParam('pasta', null)} />
        )}
      </QuickListenProvider>
    </div>
  );
}

function Chip({ active, onClick, children }: { active: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button type="button" className={`${styles.chip} ${active ? styles.chipActive : ''}`} aria-pressed={active} onClick={onClick}>
      {children}
    </button>
  );
}

function ListSkeleton({ rows = 5 }: { rows?: number }) {
  return (
    <div className={styles.skeletons} aria-label="Carregando documentos" role="status">
      {Array.from({ length: rows }, (_, i) => (
        <div key={i} className={styles.skeletonRow}>
          <Skeleton width={44} height={52} />
          <div className={styles.skeletonText}>
            <Skeleton width="60%" height={16} />
            <Skeleton width="35%" height={12} />
          </div>
        </div>
      ))}
    </div>
  );
}
