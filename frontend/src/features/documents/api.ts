import { api } from '../../services/api/client';
import type { components, paths } from '../../services/api/schema';
import { offlineDocument, offlinePages, withOffline } from '../offline/offlineStore';

export type DocumentItem = components['schemas']['DocumentResponse'];
export type DocumentPage = components['schemas']['PageResponse'];
export type Folder = components['schemas']['FolderResponse'];
export type TagItem = components['schemas']['TagResponse'];
export type ReadingProgress = components['schemas']['ReadingProgressResponse'];
export type Bookmark = components['schemas']['BookmarkResponse'];
export type DocumentListQuery = NonNullable<paths['/api/v1/documents']['get']['parameters']['query']>;
export type DocumentPageResult = components['schemas']['DocumentResponsePagedResponse'];
export type Category = components['schemas']['CategoryResponse'];
export type SearchResult = components['schemas']['SearchResponse'];
export type CategoryColor = 'gray' | 'blue' | 'green' | 'yellow' | 'orange' | 'red' | 'purple' | 'pink';

export const PAGE_SIZE = 30;

export async function listDocuments(query: DocumentListQuery) {
  const { data } = await api.GET('/api/v1/documents', { params: { query } });
  return data!;
}

export async function recentDocuments(take = 5) {
  const { data } = await api.GET('/api/v1/documents/recent', { params: { query: { take } } });
  return data!;
}

export async function getDocument(id: string) {
  return withOffline(
    async () => (await api.GET('/api/v1/documents/{id}', { params: { path: { id } } })).data!,
    () => offlineDocument(id),
  );
}

export async function renameDocument(id: string, title: string) {
  const { data } = await api.PUT('/api/v1/documents/{id}/title', { params: { path: { id } }, body: { title } });
  return data!;
}

export async function moveDocument(id: string, folderId: string | null) {
  const { data } = await api.PUT('/api/v1/documents/{id}/folder', { params: { path: { id } }, body: { folderId } });
  return data!;
}

export async function setFavorite(id: string, isFavorite: boolean) {
  const { data } = await api.PUT('/api/v1/documents/{id}/favorite', { params: { path: { id } }, body: { isFavorite } });
  return data!;
}

export async function setTags(id: string, tags: string[]) {
  const { data } = await api.PUT('/api/v1/documents/{id}/tags', { params: { path: { id } }, body: { tags } });
  return data!;
}

export async function deleteDocument(id: string) {
  await api.DELETE('/api/v1/documents/{id}', { params: { path: { id } } });
}

export async function reprocessDocument(id: string) {
  const { data } = await api.POST('/api/v1/documents/{id}/reprocess', { params: { path: { id } } });
  return data!;
}

export type OcrLine = components['schemas']['OcrLine'];

/** Posição das palavras reconhecidas pelo OCR numa página digitalizada (vazia nas outras). */
export async function getOcrLayout(id: string, page: number) {
  const { data } = await api.GET('/api/v1/documents/{id}/pages/{page}/ocr-layout', { params: { path: { id, page } } });
  return data!.lines;
}

export async function getPages(id: string, from: number, to: number) {
  return withOffline(
    async () => (await api.GET('/api/v1/documents/{id}/pages', { params: { path: { id }, query: { from, to } } })).data!,
    () => offlinePages(id, from, to),
  );
}

export async function listFolders() {
  const { data } = await api.GET('/api/v1/folders');
  return data!;
}

export async function createFolder(name: string) {
  const { data } = await api.POST('/api/v1/folders', { body: { name, parentId: null } });
  return data!;
}

export async function renameFolder(id: string, name: string) {
  const { data } = await api.PUT('/api/v1/folders/{id}', { params: { path: { id } }, body: { name, parentId: null } });
  return data!;
}

export async function deleteFolder(id: string) {
  await api.DELETE('/api/v1/folders/{id}', { params: { path: { id } } });
}

export async function setCategory(id: string, categoryId: string | null) {
  const { data } = await api.PUT('/api/v1/documents/{id}/category', { params: { path: { id } }, body: { categoryId } });
  return data!;
}

export async function listCategories() {
  const { data } = await api.GET('/api/v1/categories');
  return data!;
}

export async function createCategory(name: string, color: CategoryColor) {
  const { data } = await api.POST('/api/v1/categories', { body: { name, color } });
  return data!;
}

export async function updateCategory(id: string, name: string, color: CategoryColor) {
  const { data } = await api.PUT('/api/v1/categories/{id}', { params: { path: { id } }, body: { name, color } });
  return data!;
}

export async function deleteCategory(id: string) {
  await api.DELETE('/api/v1/categories/{id}', { params: { path: { id } } });
}

/** Páginas onde o termo aparece no texto dos PDFs, com um trecho em volta. */
export async function searchContent(q: string, documentId?: string) {
  const { data } = await api.GET('/api/v1/search', { params: { query: { q, documentId } } });
  return data!;
}

export async function listTags() {
  const { data } = await api.GET('/api/v1/tags');
  return data!;
}

export async function getProgress(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/progress', { params: { path: { documentId } } });
  return data!;
}

export async function saveProgress(documentId: string, currentPage: number, listeningSentence: number | null) {
  const { data } = await api.PUT('/api/v1/documents/{documentId}/progress', {
    params: { path: { documentId } },
    body: { currentPage, listeningSentence },
  });
  return data!;
}

export async function listBookmarks(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/bookmarks', { params: { path: { documentId } } });
  return data!;
}

export async function addBookmark(documentId: string, page: number, label: string | null) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/bookmarks', { params: { path: { documentId } }, body: { page, label } });
  return data!;
}

export async function deleteBookmark(documentId: string, bookmarkId: string) {
  await api.DELETE('/api/v1/documents/{documentId}/bookmarks/{bookmarkId}', { params: { path: { documentId, bookmarkId } } });
}

/** Endereço do PDF original (mesma origem, com o cookie de sessão). */
export const documentFileUrl = (id: string) => `/api/v1/documents/${id}/file`;
