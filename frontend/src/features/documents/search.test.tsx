import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { ContentSearchResults } from './ContentSearchResults';

let meaningAvailable = true;

vi.mock('./api', async (original) => ({
  ...(await original<typeof import('./api')>()),
  searchContent: async (q: string) => ({
    query: q,
    truncated: false,
    meaningAvailable,
    hits: [
      { documentId: 'd1', title: 'Contrato', page: 3, snippet: 'Reajuste anual pelo IPCA.', match: 'Exact' },
      { documentId: 'd2', title: 'Relatório', page: 7, snippet: 'Correção pela inflação do período.', match: 'Meaning' },
    ],
  }),
}));

function show(query: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <ContentSearchResults query={query} />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('ContentSearchResults', () => {
  it('mostra a página, marca a frase exata e diz quando o resultado veio pelo sentido', async () => {
    show('reajuste');
    expect(await screen.findByText('Reajuste')).toHaveProperty('tagName', 'MARK');
    expect(screen.getByText(/parecido pelo sentido/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Relatório · p\. 7/ })).toHaveAttribute('href', '/documentos/d2?pagina=7');
  });

  it('avisa quando a busca pelo sentido está fora do ar', async () => {
    meaningAvailable = false;
    show('ipca');
    expect(await screen.findByText(/busca pelo sentido está fora do ar/)).toBeInTheDocument();
  });
});
