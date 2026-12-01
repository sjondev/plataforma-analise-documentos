import { describe, expect, it } from 'vitest';
import { Route } from 'react-router-dom';
import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { LoginPage } from './LoginPage';
import { json, mockApi, renderAt } from '../test/render';

const routes = (
  <>
    <Route path="/entrar" element={<LoginPage />} />
    <Route path="/" element={<p>Tela inicial</p>} />
  </>
);

describe('LoginPage', () => {
  it('valida antes de enviar e liga o erro ao campo', async () => {
    const calls = mockApi({});
    renderAt('/entrar', routes);
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));

    const email = screen.getByLabelText('E-mail');
    expect(email).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByText('Informe o e-mail.')).toBeInTheDocument();
    expect(calls).toHaveLength(0);
  });

  it('envia o token CSRF e entra na conta', async () => {
    const calls = mockApi({
      'GET /api/v1/auth/csrf': () => json(200, { token: 'tok-123', headerName: 'X-XSRF-TOKEN' }),
      'POST /api/v1/auth/login': () => json(200, { id: '1', email: 'm@exemplo.com', displayName: 'Maria', roles: ['Usuario'] }),
    });
    renderAt('/entrar', routes);
    await userEvent.type(screen.getByLabelText('E-mail'), 'm@exemplo.com');
    await userEvent.type(screen.getByLabelText('Senha'), 'senha-forte-123');
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));

    expect(await screen.findByText('Tela inicial')).toBeInTheDocument();
    const login = calls.find((c) => c.url.endsWith('/api/v1/auth/login'))!;
    expect(login.headers.get('X-XSRF-TOKEN')).toBe('tok-123');
  });

  it('mostra a mensagem da API quando a senha está errada', async () => {
    mockApi({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-XSRF-TOKEN' }),
      'POST /api/v1/auth/login': () => json(401, { status: 401, title: 'Não foi possível entrar', detail: 'E-mail ou senha incorretos.' }),
    });
    renderAt('/entrar', routes);
    await userEvent.type(screen.getByLabelText('E-mail'), 'm@exemplo.com');
    await userEvent.type(screen.getByLabelText('Senha'), 'errada-errada');
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('E-mail ou senha incorretos.');
  });

  it('oferece reenviar a confirmação quando o e-mail não foi confirmado', async () => {
    mockApi({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-XSRF-TOKEN' }),
      'POST /api/v1/auth/login': () => json(403, { status: 403, title: 'E-mail não confirmado', detail: 'Confirme seu e-mail.' }),
      'POST /api/v1/auth/resend-confirmation': () => new Response(null, { status: 202 }),
    });
    renderAt('/entrar', routes);
    await userEvent.type(screen.getByLabelText('E-mail'), 'm@exemplo.com');
    await userEvent.type(screen.getByLabelText('Senha'), 'senha-forte-123');
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Reenviar link de confirmação' }));

    expect(await screen.findByText(/Enviamos um novo link/)).toBeInTheDocument();
  });

  it('avisa sem conexão em vez de quebrar', async () => {
    globalThis.fetch = (() => Promise.reject(new TypeError('Failed to fetch'))) as typeof fetch;
    renderAt('/entrar', routes);
    await userEvent.type(screen.getByLabelText('E-mail'), 'm@exemplo.com');
    await userEvent.type(screen.getByLabelText('Senha'), 'senha-forte-123');
    await userEvent.click(screen.getByRole('button', { name: 'Entrar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Sem conexão com o servidor');
  });
});
