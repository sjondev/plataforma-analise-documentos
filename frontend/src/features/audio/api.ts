import { api } from '../../services/api/client';
import type { components } from '../../services/api/schema';

export type Audio = components['schemas']['AudioResponse'];
export type AudioStatus = components['schemas']['AudioStatusResponse'];
export type AudioVoice = components['schemas']['TextToSpeechVoice'];
export type CreateAudio = components['schemas']['CreateAudioRequest'];
export type LibraryAudio = components['schemas']['LibraryAudioResponse'];

export async function getAudioStatus() {
  const { data } = await api.GET('/api/v1/audio/status');
  return data!;
}

/** O áudio do documento inteiro de cada documento (botão "Baixar áudio" da biblioteca). */
export async function listLibraryAudios() {
  const { data } = await api.GET('/api/v1/audio/library');
  return data!;
}

export async function listAudios(documentId: string) {
  const { data } = await api.GET('/api/v1/documents/{documentId}/audios', { params: { path: { documentId } } });
  return data!;
}

export async function createAudio(documentId: string, body: CreateAudio) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/audios', { params: { path: { documentId } }, body });
  return data!;
}

export async function retryAudio(documentId: string, audioId: string) {
  const { data } = await api.POST('/api/v1/documents/{documentId}/audios/{audioId}/retry', { params: { path: { documentId, audioId } } });
  return data!;
}

export async function deleteAudio(documentId: string, audioId: string) {
  await api.DELETE('/api/v1/documents/{documentId}/audios/{audioId}', { params: { path: { documentId, audioId } } });
}

/** Endereço do MP3. download=false para tocar no navegador; true (padrão) para salvar o arquivo. */
export function audioFileUrl(documentId: string, audioId: string, download = true) {
  return `/api/v1/documents/${documentId}/audios/${audioId}/file${download ? '' : '?download=false'}`;
}
