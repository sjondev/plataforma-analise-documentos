import { describe, expect, it } from 'vitest';
import { Route } from 'react-router-dom';
import { screen } from '@testing-library/react';
import { RequireAuth } from './RequireAuth';
import { json, mockApi, renderAt } from '../../test/render';

const routes = (
  <>
    <Route path="/entrar" element={<p>Tela de login</p>} />
    <Route
      path="/"
      element={
        <RequireAuth>
          <p>Área logada</p>
        </RequireAuth>
      }
    />
  </>
);

describe('RequireAuth', () => {
  it('leva para o login quando não há sessão', async () => {
    mockApi({ 'GET /api/v1/auth/me': () => json(401, { status: 401 }) });
    renderAt('/', routes);
    expect(await screen.findByText('Tela de login')).toBeInTheDocument();
  });

  it('mostra a área logada quando há sessão', async () => {
    mockApi({ 'GET /api/v1/auth/me': () => json(200, { id: '1', email: 'a@b.com', displayName: 'Ana', roles: [] }) });
    renderAt('/', routes);
    expect(await screen.findByText('Área logada')).toBeInTheDocument();
  });
});

describe('RequireAuth sem conexão', () => {
  it('mostra erro com opção de tentar de novo, sem mandar para o login', async () => {
    globalThis.fetch = (() => Promise.reject(new TypeError('Failed to fetch'))) as typeof fetch;
    renderAt('/', routes);
    expect(await screen.findByText('Não foi possível conectar', {}, { timeout: 4000 })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tentar de novo' })).toBeInTheDocument();
  });
});
