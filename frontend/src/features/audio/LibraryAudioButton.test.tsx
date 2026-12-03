import { expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { json, mockApi } from '../../test/render';
import { LibraryAudioButton } from './LibraryAudioButton';

vi.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: class {
    withUrl() {
      return this;
    }
    withAutomaticReconnect() {
      return this;
    }
    configureLogging() {
      return this;
    }
    build() {
      return { on() {}, start: () => Promise.resolve(), stop: () => Promise.resolve() };
    }
  },
  LogLevel: {},
}));

const status = () => json(200, { available: true, provider: 'Local', reason: null, voices: [], paidQuota: null });

function renderRows() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <LibraryAudioButton documentId="pronto" title="Contrato" />
      <LibraryAudioButton documentId="gerando" title="Relatório" />
      <LibraryAudioButton documentId="novo" title="Livro" />
    </QueryClientProvider>,
  );
}

it('baixa o áudio pronto, mostra o andamento e pede o áudio do documento inteiro com um toque', async () => {
  const user = userEvent.setup();
  const calls = mockApi({
    'GET /api/v1/audio/status': status,
    'GET /api/v1/audio/library': () =>
      json(200, [
        {
          documentId: 'pronto',
          audioId: 'a1',
          status: 'Ready',
          progressPercent: 100,
          durationSeconds: 60,
          sizeBytes: 1000,
          failureReason: null,
        },
        {
          documentId: 'gerando',
          audioId: 'a2',
          status: 'Generating',
          progressPercent: 42,
          durationSeconds: 0,
          sizeBytes: 0,
          failureReason: null,
        },
      ]),
    'GET /api/v1/auth/csrf': () => json(200, { token: 't' }),
    'POST /api/v1/documents/novo/audios': () => json(202, {}),
  });
  renderRows();

  expect(await screen.findByRole('link', { name: 'Baixar o áudio de Contrato (MP3)' })).toHaveAttribute(
    'href',
    '/api/v1/documents/pronto/audios/a1/file',
  );
  expect(screen.getByRole('status', { name: /Gerando o áudio de Relatório: 42%/ })).toHaveTextContent('42%');

  await user.click(screen.getByRole('button', { name: 'Gerar e baixar o áudio de Livro' }));
  const post = calls.find((c) => c.method === 'POST')!;
  expect(post.url).toContain('/api/v1/documents/novo/audios');
  expect(await post.json()).toEqual({});
});

it('explica quando não dá para gerar', async () => {
  const user = userEvent.setup();
  mockApi({
    'GET /api/v1/audio/status': status,
    'GET /api/v1/audio/library': () => json(200, []),
    'GET /api/v1/auth/csrf': () => json(200, { token: 't' }),
    'POST /api/v1/documents/novo/audios': () =>
      json(409, { title: 'Conflito', status: 409, detail: 'Você já tem 3 áudios sendo gerados. Aguarde um deles terminar.' }),
  });
  HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
    this.open = true;
  };
  renderRows();
  await user.click(await screen.findByRole('button', { name: 'Gerar e baixar o áudio de Livro' }));
  expect(await screen.findByText('Você já tem 3 áudios sendo gerados. Aguarde um deles terminar.')).toBeInTheDocument();
});
