using System.Security.Cryptography;
using System.Text;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Study;

/// <summary>
/// Compara documentos (worker de IA). O espaço da chamada é dividido entre eles: documento que não cabe na sua parte
/// entra pelos resumos completos das partes (nada é cortado). Resultado em cache pelos hashes dos arquivos.
/// </summary>
public sealed class ComparisonRunner(IAppDbContext db, IAiGateway ai, IAiResultCache cache, DocumentContentBuilder content, TimeProvider clock)
{
    public const int MaxTokens = 16000;

    public async Task RunAsync(Guid comparisonId, Guid ownerId, Func<Comparison, int, string, Task> onProgress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        var comparison = await db.Comparisons.Include(c => c.Documents).SingleOrDefaultAsync(c => c.Id == comparisonId && c.OwnerId == ownerId, ct);
        if (comparison is null || comparison.Status is AnalysisStatus.Done or AnalysisStatus.Failed)
        {
            return;
        }

        var ids = comparison.Documents.OrderBy(d => d.Ordinal).Select(d => d.DocumentId).ToList();
        var documents = await db.Documents.AsNoTracking().Where(d => ids.Contains(d.Id) && d.OwnerId == ownerId).ToListAsync(ct);
        if (documents.Count != ids.Count || documents.Any(d => d.Status != DocumentStatus.Ready))
        {
            await FailAsync(comparison, "Algum documento não está pronto (ou foi apagado).", onProgress, ct);
            return;
        }

        comparison.Start();
        await db.SaveChangesAsync(ct);
        await onProgress(comparison, 2, "Preparando os documentos");
        if (!ai.Status.Configured)
        {
            await FailAsync(comparison, AiErrors.NotConfigured().Message, onProgress, ct);
            return;
        }

        var ordered = ids.Select(id => documents.Single(d => d.Id == id)).ToList();
        var cacheKey = CacheKey(ordered, comparison.Instruction);
        var cached = await cache.GetAsync(cacheKey, ct);
        if (cached is not null)
        {
            comparison.Complete(cached, ai.Status.Model!, PromptLibrary.Compare.Id, fromCache: true, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await onProgress(comparison, 100, "Pronto");
            return;
        }

        try
        {
            var limit = DocumentContentBuilder.DirectLimitChars / ordered.Count;
            var parts = new List<string>();
            for (var i = 0; i < ordered.Count; i++)
            {
                var index = i;
                parts.Add(await content.BuildAsync(
                    ordered[i],
                    limit,
                    (fraction, step) => onProgress(comparison, 5 + (int)(75.0 * (index + fraction) / ordered.Count), $"D{index + 1}: {step}"),
                    ct,
                    $" id=\"D{i + 1}\""));
                await onProgress(comparison, 5 + (int)(75.0 * (i + 1) / ordered.Count), $"Documento {i + 1} de {ordered.Count} preparado");
            }

            var pedido = comparison.Instruction is null ? string.Empty : $"\n\n<pedido>\n{PromptSafety.Escape(comparison.Instruction)}\n</pedido>";
            await onProgress(comparison, 85, "Comparando");
            var result = await ai.CompleteAsync(
                new AiRequest(ownerId, "compare", PromptLibrary.System(PromptLibrary.Compare), [new AiText(string.Join("\n\n", parts) + pedido)], MaxTokens), ct);
            var text = result.Truncated ? result.Text + "\n\n> A resposta foi cortada por ter atingido o tamanho máximo." : result.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new AiInvalidOutputException("A IA devolveu uma resposta vazia.");
            }

            comparison.Complete(text, result.Model, PromptLibrary.Compare.Id, fromCache: false, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await cache.SetAsync(cacheKey, text, ct);
            await onProgress(comparison, 100, "Pronto");
        }
        catch (Exception e) when (e is QuotaExceededException or ServiceUnavailableException or AiRefusedException or AiInvalidOutputException)
        {
            await FailAsync(comparison, e.Message, onProgress, ct);
        }
    }

    private string CacheKey(IReadOnlyList<Document> documents, string? instruction)
    {
        var docs = string.Join(",", documents.Select(d => $"{d.Sha256}/{d.VisualStatus}"));
        var raw = $"{docs}|{instruction?.Trim().ToLowerInvariant()}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..32];
        return $"compare:{hash}:{PromptLibrary.Compare.Id}:{PromptLibrary.SummarizePart.Id}:{PromptLibrary.Visual.Id}:{ai.Status.Provider}:{ai.Status.Model}";
    }

    private async Task FailAsync(Comparison comparison, string reason, Func<Comparison, int, string, Task> onProgress, CancellationToken ct)
    {
        comparison.Fail(reason, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await onProgress(comparison, 100, "Falhou");
    }
}
