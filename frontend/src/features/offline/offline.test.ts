import { describe, expect, it } from 'vitest';
import { ApiError, NetworkError } from '../../services/api/errors';
import { isNetworkError, withOffline } from './offlineStore';

describe('modo offline', () => {
  it('usa a cópia do aparelho só quando falta conexão', async () => {
    const offline = async () => 'cópia';
    await expect(withOffline(async () => 'online', offline)).resolves.toBe('online');
    await expect(withOffline(() => Promise.reject(new NetworkError()), offline)).resolves.toBe('cópia');
    await expect(withOffline(() => Promise.reject(new ApiError(504, { status: 504 })), offline)).resolves.toBe('cópia');
  });

  it('não esconde erro da API nem inventa dado quando não há cópia', async () => {
    const notFound = new ApiError(404, { status: 404, title: 'Não encontrado' });
    await expect(
      withOffline(
        () => Promise.reject(notFound),
        async () => 'cópia',
      ),
    ).rejects.toBe(notFound);
    const network = new NetworkError();
    await expect(
      withOffline(
        () => Promise.reject(network),
        async () => null,
      ),
    ).rejects.toBe(network);
    expect(isNetworkError(new ApiError(500, { status: 500 }))).toBe(false);
  });
});
