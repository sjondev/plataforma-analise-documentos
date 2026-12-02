using System.Net.Http.Json;
using AnaliseDocumentos.Application.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Infrastructure.Ai;

/// <summary>
/// Embeddings com o modelo multilíngue local (container "embeddings"). Roda sem internet e sem custo por uso:
/// o texto dos documentos não sai do servidor para gerar os vetores. Vazão limitada por MaxConcurrency.
/// </summary>
internal sealed class LocalEmbeddingService(HttpClient http, IOptions<EmbeddingOptions> options) : IEmbeddingService, IDisposable
{
    private readonly SemaphoreSlim _gate = new(options.Value.MaxConcurrency, options.Value.MaxConcurrency);

    public string ModelKey => $"local-{options.Value.LocalModel}";

    public void Dispose() => _gate.Dispose();

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, EmbeddingPurpose purpose, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var tasks = texts.Select(async text =>
        {
            await _gate.WaitAsync(ct);
            try
            {
                return await EmbedOneAsync(text, ct);
            }
            finally
            {
                _gate.Release();
            }
        });
        return await Task.WhenAll(tasks);
    }

    private async Task<float[]> EmbedOneAsync(string text, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.PostAsJsonAsync("vectors", new { text }, ct);
                if ((int)response.StatusCode is 429 or >= 500 && attempt < 4)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * Math.Pow(3, attempt)), ct);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadFromJsonAsync<VectorResponse>(ct)
                    ?? throw new InvalidOperationException("Resposta vazia do serviço de embeddings.");
                return body.Vector;
            }
            catch (HttpRequestException) when (attempt < 4)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * Math.Pow(3, attempt)), ct);
            }
        }
    }

    private sealed record VectorResponse(float[] Vector, int Dim);
}

/// <summary>Embeddings pela OpenAI (opcional; exige chave da OpenAI e envia o texto para ela).</summary>
internal sealed class OpenAiEmbeddingService(IEmbeddingGenerator<string, Embedding<float>> generator, IOptions<EmbeddingOptions> options) : IEmbeddingService
{
    public string ModelKey => $"openai-{options.Value.OpenAIModel}";

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, EmbeddingPurpose purpose, CancellationToken ct)
    {
        var result = new List<float[]>(texts.Count);
        foreach (var batch in texts.Chunk(options.Value.BatchSize))
        {
            var embeddings = await generator.GenerateAsync(batch, cancellationToken: ct);
            result.AddRange(embeddings.Select(e => e.Vector.ToArray()));
        }

        return result;
    }
}
