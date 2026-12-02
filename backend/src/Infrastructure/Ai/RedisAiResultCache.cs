using AnaliseDocumentos.Application.Ai;
using Microsoft.Extensions.Caching.Distributed;

namespace AnaliseDocumentos.Infrastructure.Ai;

/// <summary>Resultados de IA no Redis por 30 dias. A chave inclui hash do arquivo, modo, versão do prompt e modelo.</summary>
internal sealed class RedisAiResultCache(IDistributedCache cache) : IAiResultCache
{
    private static readonly DistributedCacheEntryOptions Entry = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(30) };

    public async Task<string?> GetAsync(string key, CancellationToken ct)
    {
        try
        {
            return await cache.GetStringAsync(key, ct);
        }
        catch (Exception e) when (e is StackExchange.Redis.RedisException or TimeoutException)
        {
            return null; // Cache fora do ar não impede a análise; só não economiza.
        }
    }

    public async Task SetAsync(string key, string value, CancellationToken ct)
    {
        try
        {
            await cache.SetStringAsync(key, value, Entry, ct);
        }
        catch (Exception e) when (e is StackExchange.Redis.RedisException or TimeoutException)
        {
            // Idem.
        }
    }
}
