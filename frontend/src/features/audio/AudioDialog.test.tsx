import { expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { json, mockApi } from '../../test/render';
import { AudioDialog } from './AudioDialog';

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

const DOC = 'd1';
const base = {
  documentId: DOC,
  provider: 'Local',
  voice: 'pt_BR-faber-medium',
  speed: 1,
  isPaid: false,
  sizeBytes: 0,
  durationSeconds: 0,
  skippedPages: 0,
  failureReason: null,
  createdAt: '2026-12-02T04:00:00Z',
  completedAt: null,
  title: null,
};

function renderDialog() {
  HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
    this.open = true;
  };
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <AudioDialog documentId={DOC} pageCount={40} currentPage={5} pdf={null} onClose={() => undefined} />
    </QueryClientProvider>,
  );
}

it('lista os áudios prontos, em andamento e com falha, e pede um novo por páginas', async () => {
  const user = userEvent.setup();
  const audios = [
    {
      ...base,
      id: 'a1',
      pageStart: 1,
      pageEnd: 40,
      status: 'Ready',
      progressPercent: 100,
      sizeBytes: 2_400_000,
      durationSeconds: 3900,
      skippedPages: 2,
    },
    { ...base, id: 'a2', pageStart: 3, pageEnd: 9, title: 'Capítulo 2', status: 'Generating', progressPercent: 42 },
    {
      ...base,
      id: 'a3',
      pageStart: 10,
      pageEnd: 10,
      status: 'Failed',
      progressPercent: 0,
      failureReason: 'O serviço de voz não respondeu.',
    },
  ];
  const calls = mockApi({
    'GET /api/v1/audio/status': () =>
      json(200, {
        available: true,
        provider: 'Local',
        reason: null,
        voices: [{ id: 'pt_BR-faber-medium', name: 'Faber', language: 'pt-BR', isDefault: true, isPaid: false }],
      }),
    [`GET /api/v1/documents/${DOC}/audios`]: () => json(200, audios),
    'GET /api/v1/auth/csrf': () => json(200, { token: 't' }),
    [`POST /api/v1/documents/${DOC}/audios`]: () =>
      json(202, { ...base, id: 'a4', pageStart: 5, pageEnd: 14, status: 'Queued', progressPercent: 0 }),
  });
  renderDialog();

  const ready = (await screen.findByText('Documento inteiro')).closest('article')!;
  expect(within(ready).getByText(/1 h 05 min/)).toBeInTheDocument();
  expect(within(ready).getByText(/2 páginas sem texto ficaram de fora/)).toBeInTheDocument();
  expect(within(ready).getByRole('link', { name: /Baixar Documento inteiro/ })).toHaveAttribute(
    'href',
    `/api/v1/documents/${DOC}/audios/a1/file`,
  );
  expect(screen.getByText('Gerando… 42%')).toBeInTheDocument();
  expect(screen.getByText('O serviço de voz não respondeu.')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Tentar de novo' })).toBeInTheDocument();

  await user.click(screen.getByLabelText('Algumas páginas'));
  await user.click(screen.getByRole('button', { name: 'Gerar áudio' }));
  const post = calls.find((c) => c.method === 'POST')!;
  expect(await post.json()).toEqual({ pageStart: 5, pageEnd: 14, speed: 1, voice: null });
});

it('explica quando o serviço de voz está fora do ar', async () => {
  mockApi({
    'GET /api/v1/audio/status': () =>
      json(200, { available: false, provider: 'Local', reason: 'O serviço de voz está fora do ar agora.', voices: [] }),
    [`GET /api/v1/documents/${DOC}/audios`]: () => json(200, []),
  });
  renderDialog();
  expect(await screen.findByText('O serviço de voz está fora do ar agora.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Gerar áudio' })).not.toBeInTheDocument();
  expect(screen.getByText('Nenhum áudio gerado ainda.')).toBeInTheDocument();
});

it('avisa que a voz paga envia o texto e mostra o uso do mês', async () => {
  const user = userEvent.setup();
  const calls = mockApi({
    'GET /api/v1/audio/status': () =>
      json(200, {
        available: true,
        provider: 'Local',
        reason: null,
        voices: [
          { id: 'pt_BR-faber-medium', name: 'Faber (masculina, português do Brasil)', language: 'pt-BR', isDefault: true, isPaid: false },
          { id: 'pt_BR-cadu-medium', name: 'Cadu (masculina, português do Brasil)', language: 'pt-BR', isDefault: false, isPaid: false },
          { id: 'azure:pt-BR-FranciscaNeural', name: 'Francisca (feminina, neural)', language: 'pt-BR', isDefault: false, isPaid: true },
        ],
        paidQuota: { usedCharacters: 12000, limitCharacters: 300000 },
      }),
    [`GET /api/v1/documents/${DOC}/audios`]: () => json(200, []),
    'GET /api/v1/auth/csrf': () => json(200, { token: 't' }),
    [`POST /api/v1/documents/${DOC}/audios`]: () =>
      json(202, { ...base, id: 'a9', pageStart: 1, pageEnd: 40, isPaid: true, status: 'Queued', progressPercent: 0 }),
  });
  renderDialog();

  const select = await screen.findByLabelText('Voz');
  expect(within(select).getByRole('option', { name: 'Padrão (Faber)' })).toBeInTheDocument();
  expect(within(select).getByRole('group', { name: 'Pagas (online, mais naturais)' })).toBeInTheDocument();
  expect(screen.queryByText('Voz paga e online')).not.toBeInTheDocument();

  await user.selectOptions(select, 'azure:pt-BR-FranciscaNeural');
  expect(screen.getByText('Voz paga e online')).toBeInTheDocument();
  expect(screen.getByText(/enviado à Microsoft/)).toHaveTextContent('12.000 de 300.000');

  await user.click(screen.getByRole('button', { name: 'Gerar áudio' }));
  const post = calls.find((c) => c.method === 'POST')!;
  expect(await post.json()).toEqual({ speed: 1, voice: 'azure:pt-BR-FranciscaNeural' });
});
