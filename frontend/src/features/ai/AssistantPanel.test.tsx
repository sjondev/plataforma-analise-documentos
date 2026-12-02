import { expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { DocumentItem } from '../documents/api';
import { AssistantPanel } from './AssistantPanel';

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

vi.mock('./api', async (original) => ({
  ...(await original<typeof import('./api')>()),
  getAiStatus: async () => ({
    configured: false,
    provider: 'Anthropic',
    model: 'claude-opus-5-5',
    reason: 'Falta a chave da Anthropic (Claude): defina ANTHROPIC_API_KEY.',
    usage: { spentThisMonthUsd: 0, monthlyLimitUsd: 5, tokensThisMonth: 0, requestsThisMonth: 0 },
  }),
  listConversations: async () => [],
  listAnalyses: async () => [],
  getElements: async () => [],
  getCoverage: async () => ({
    documentId: 'd',
    pageCount: 2,
    pagesWithText: 2,
    pagesFromOcr: 1,
    pagesWithoutText: 0,
    pagesFailed: 0,
    pagesWithVisuals: 1,
    pagesVisualDone: 0,
    pagesVisualMissing: 1,
    elementCount: 0,
    indexStatus: 'Indexed',
    chunkCount: 3,
    visualStatus: 'Unavailable',
    visualStatusReason: 'Gráficos, tabelas e imagens não foram interpretados porque a IA não está configurada.',
    pages: [
      {
        number: 2,
        textStatus: 'Done',
        textSource: 'Ocr',
        wordCount: 40,
        ocrConfidence: 91.2,
        textLimitation: null,
        visualStatus: 'Unavailable',
        visualLimitation: null,
        elements: [],
      },
    ],
  }),
}));

const doc = { id: 'd', status: 'Ready', indexStatus: 'Indexed', visualStatus: 'Unavailable' } as unknown as DocumentItem;

it('mostra por que o chat e as análises estão indisponíveis e o relatório de cobertura', async () => {
  const onOpenPage = vi.fn();
  render(
    <QueryClientProvider client={new QueryClient()}>
      <AssistantPanel doc={doc} onOpenPage={onOpenPage} />
    </QueryClientProvider>,
  );

  expect(await screen.findByText(/defina ANTHROPIC_API_KEY/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Enviar' })).toBeDisabled();

  await userEvent.click(screen.getByRole('tab', { name: 'Análises' }));
  expect(await screen.findByRole('button', { name: /Gerar análise/ })).toBeDisabled();

  await userEvent.click(screen.getByRole('tab', { name: 'Cobertura' }));
  expect(await screen.findByText('Texto por OCR (91% de confiança) · Análise visual indisponível')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: /Analisar gráficos/ })).not.toBeInTheDocument();
  await userEvent.click(screen.getByRole('button', { name: 'p. 2' }));
  expect(onOpenPage).toHaveBeenCalledWith(2);
});
