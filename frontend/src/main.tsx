import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { App } from './App';
import { UpdatePrompt } from './components/UpdatePrompt';
import { applyTheme, initialTheme } from './hooks/useTheme';
import { ApiError } from './services/api/errors';
import './styles/global.css';

applyTheme(initialTheme());

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      refetchOnWindowFocus: true,
      // Tenta mesmo sem internet: a função cai na cópia guardada no aparelho (modo offline) ou mostra o erro,
      // em vez de ficar carregando para sempre.
      networkMode: 'offlineFirst',
      // Erros 4xx não melhoram tentando de novo.
      retry: (count, error) => !(error instanceof ApiError && error.status < 500) && count < 2,
    },
  },
});

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <App />
      </BrowserRouter>
      <UpdatePrompt />
    </QueryClientProvider>
  </StrictMode>,
);
