import { useInfiniteQuery, useMutation, useQuery, useQueryClient, type InfiniteData } from '@tanstack/react-query';
import * as api from './api';
import type { DocumentItem, DocumentListQuery, DocumentPageResult } from './api';

export const documentKeys = {
  all: ['documents'] as const,
  lists: ['documents', 'list'] as const,
  list: (query: DocumentListQuery) => ['documents', 'list', query] as const,
  recent: ['documents', 'recent'] as const,
  detail: (id: string) => ['documents', 'detail', id] as const,
  progress: (id: string) => ['documents', 'progress', id] as const,
  bookmarks: (id: string) => ['documents', 'bookmarks', id] as const,
  folders: ['folders'] as const,
  tags: ['tags'] as const,
  categories: ['categories'] as const,
  search: (q: string) => ['documents', 'search', q] as const,
};

export function useDocumentList(query: Omit<DocumentListQuery, 'Page' | 'PageSize'>) {
  return useInfiniteQuery({
    queryKey: documentKeys.list(query),
    queryFn: ({ pageParam }) => api.listDocuments({ ...query, Page: pageParam, PageSize: api.PAGE_SIZE }),
    initialPageParam: 1,
    getNextPageParam: (last) => (last.page * last.pageSize < last.totalCount ? last.page + 1 : undefined),
  });
}

export function useRecentDocuments() {
  return useQuery({ queryKey: documentKeys.recent, queryFn: () => api.recentDocuments(5) });
}

export function useDocument(id: string) {
  return useQuery({ queryKey: documentKeys.detail(id), queryFn: () => api.getDocument(id) });
}

export function useFolders() {
  return useQuery({ queryKey: documentKeys.folders, queryFn: api.listFolders, staleTime: 60_000 });
}

export function useCategories() {
  return useQuery({ queryKey: documentKeys.categories, queryFn: api.listCategories, staleTime: 60_000 });
}

/** Busca no conteúdo (texto das páginas). Só roda com 2 caracteres ou mais. */
export function useContentSearch(q: string) {
  const term = q.trim();
  return useQuery({
    queryKey: documentKeys.search(term),
    queryFn: () => api.searchContent(term),
    enabled: term.length >= 2,
    staleTime: 30_000,
  });
}

export function useTags() {
  return useQuery({ queryKey: documentKeys.tags, queryFn: api.listTags, staleTime: 60_000 });
}

/** Troca um documento em todas as listas e no detalhe, sem recarregar (usado pelas ações e pelo tempo real). */
export function patchDocumentInCache(client: ReturnType<typeof useQueryClient>, id: string, patch: (doc: DocumentItem) => DocumentItem) {
  client.setQueryData<DocumentItem>(documentKeys.detail(id), (doc) => (doc ? patch(doc) : doc));
  client.setQueriesData<InfiniteData<DocumentPageResult>>({ queryKey: documentKeys.lists }, (data) =>
    data
      ? { ...data, pages: data.pages.map((page) => ({ ...page, items: page.items.map((doc) => (doc.id === id ? patch(doc) : doc)) })) }
      : data,
  );
  client.setQueryData<DocumentItem[]>(documentKeys.recent, (list) => list?.map((doc) => (doc.id === id ? patch(doc) : doc)));
}

/** Ações sobre um documento. Cada uma atualiza o cache com a resposta da API. */
export function useDocumentActions() {
  const client = useQueryClient();
  const replace = (doc: DocumentItem) => patchDocumentInCache(client, doc.id, () => doc);
  const refreshLists = () => {
    void client.invalidateQueries({ queryKey: documentKeys.lists });
    void client.invalidateQueries({ queryKey: documentKeys.folders });
    void client.invalidateQueries({ queryKey: documentKeys.tags });
    void client.invalidateQueries({ queryKey: documentKeys.categories });
  };

  return {
    rename: useMutation({ mutationFn: (v: { id: string; title: string }) => api.renameDocument(v.id, v.title), onSuccess: replace }),
    favorite: useMutation({
      mutationFn: (v: { id: string; isFavorite: boolean }) => api.setFavorite(v.id, v.isFavorite),
      onMutate: (v) => patchDocumentInCache(client, v.id, (doc) => ({ ...doc, isFavorite: v.isFavorite })),
      onSuccess: (doc) => {
        replace(doc);
        refreshLists();
      },
      onError: (_e, v) => patchDocumentInCache(client, v.id, (doc) => ({ ...doc, isFavorite: !v.isFavorite })),
    }),
    move: useMutation({
      mutationFn: (v: { id: string; folderId: string | null }) => api.moveDocument(v.id, v.folderId),
      onSuccess: (doc) => {
        replace(doc);
        refreshLists();
      },
    }),
    category: useMutation({
      mutationFn: (v: { id: string; categoryId: string | null }) => api.setCategory(v.id, v.categoryId),
      onSuccess: (doc) => {
        replace(doc);
        refreshLists();
      },
    }),
    tags: useMutation({
      mutationFn: (v: { id: string; tags: string[] }) => api.setTags(v.id, v.tags),
      onSuccess: (doc) => {
        replace(doc);
        refreshLists();
      },
    }),
    remove: useMutation({
      mutationFn: (id: string) => api.deleteDocument(id),
      onSuccess: (_r, id) => {
        client.removeQueries({ queryKey: documentKeys.detail(id) });
        void client.invalidateQueries({ queryKey: documentKeys.all });
        refreshLists();
      },
    }),
    reprocess: useMutation({ mutationFn: (id: string) => api.reprocessDocument(id), onSuccess: replace }),
  };
}
