using System.Text.Json;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>
/// Interpreta gráficos, tabelas, diagramas, fórmulas e anotações de cada página que precisa de análise visual,
/// com um modelo multimodal (imagem da página + texto extraído). Retomável: páginas prontas são puladas.
/// Nenhuma página fica sem explicação: falha, IA desligada ou cota esgotada viram motivo visível no relatório.
/// </summary>
public sealed class VisualAnalyzer(IAppDbContext db, IAiGateway ai, IObjectStorage storage, IAiResultCache cache, TimeProvider clock)
{
    public const int MaxOutputTokens = 12000;

    /// <summary>Analisa as páginas pendentes. <paramref name="maxPages"/> limita o custo; <paramref name="onProgress"/> é chamado a cada página.</summary>
    public async Task RunAsync(Guid documentId, Guid ownerId, int maxPages, Func<Document, Task> onProgress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        var document = await db.Documents.Include(d => d.Pages)
            .SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct);
        if (document is null || document.Status != DocumentStatus.Ready)
        {
            return;
        }

        document.StartVisualAnalysis(clock.GetUtcNow());
        foreach (var page in document.Pages.Where(p => p.VisualStatus is PageVisualStatus.Unavailable or PageVisualStatus.Failed))
        {
            page.ResetVisual();
        }

        await db.SaveChangesAsync(ct);
        await onProgress(document);

        var pending = document.Pages.Where(p => p.VisualStatus == PageVisualStatus.Pending).OrderBy(p => p.Number).ToList();
        var alreadyDone = document.Pages.Count(p => p.VisualStatus == PageVisualStatus.Done);
        var budget = Math.Max(0, maxPages - alreadyDone);

        if (!ai.Status.Configured)
        {
            foreach (var page in pending)
            {
                page.VisualUnavailable("Gráficos, tabelas e imagens desta página não foram interpretados porque a IA não está configurada.");
            }

            pending.Clear();
        }

        foreach (var (page, index) in pending.Select((p, i) => (p, i)))
        {
            ct.ThrowIfCancellationRequested();
            if (index >= budget)
            {
                page.VisualUnavailable($"Não analisada: o limite de {maxPages} páginas com análise visual por documento foi atingido.");
                continue;
            }

            try
            {
                await AnalyzePageAsync(document, page, ct);
            }
            catch (QuotaExceededException e)
            {
                foreach (var rest in pending.Skip(index))
                {
                    rest.VisualUnavailable("Não analisada: " + e.Message);
                }

                break;
            }
            catch (Exception e) when (e is AiRefusedException or AiInvalidOutputException)
            {
                page.VisualFailed(e is AiRefusedException
                    ? "A IA recusou analisar esta página."
                    : "A IA não conseguiu descrever os elementos desta página num formato válido.");
            }

            await db.SaveChangesAsync(ct);
            await onProgress(document);
        }

        document.FinishVisualAnalysis(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await onProgress(document);
    }

    private async Task AnalyzePageAsync(Document document, DocumentPage page, CancellationToken ct)
    {
        var cacheKey = $"visual:{document.Sha256}:{page.Number}:{PromptLibrary.Visual.Id}:{ai.Status.Provider}:{ai.Status.Model}";
        VisualPageResult? result = null;
        string model = ai.Status.Model ?? "?";
        var cached = await cache.GetAsync(cacheKey, ct);
        if (cached is not null)
        {
            result = JsonSerializer.Deserialize<VisualPageResult>(cached, VisualData.Json);
        }

        if (result is null)
        {
            var image = await ReadImageAsync(document.StorageKey, page.Number, ct);
            if (image is null)
            {
                page.VisualFailed("A imagem desta página não está disponível para análise. Reprocesse o documento.");
                return;
            }

            var request = new AiRequest(
                document.OwnerId,
                "visual",
                PromptLibrary.System(PromptLibrary.Visual),
                [
                    new AiImage(image),
                    new AiText(
                        $"<documento titulo=\"{PromptSafety.Attribute(document.Title)}\">\n"
                        + PromptSafety.Page(page.Number, string.IsNullOrWhiteSpace(page.Text) ? "(sem texto extraído)" : page.Text,
                            page.TextSource == TextSource.Ocr ? "texto obtido por OCR, pode ter erros" : null)
                        + "\n</documento>\n\nAnalise os elementos visuais desta página."),
                ],
                MaxOutputTokens,
                document.Id);
            var response = await ai.CompleteStructuredAsync<VisualPageResult>(request, ct);
            result = response.Value;
            model = response.Model;
            await cache.SetAsync(cacheKey, JsonSerializer.Serialize(result, VisualData.Json), ct);
        }

        await db.PageElements.Where(e => e.DocumentId == document.Id && e.PageNumber == page.Number).ExecuteDeleteAsync(ct);
        var ordinal = 0;
        foreach (var element in result.Elements.Where(e => !string.IsNullOrWhiteSpace(e.Explanation)))
        {
            db.PageElements.Add(new PageElement(
                document.Id,
                document.OwnerId,
                page.Number,
                ordinal++,
                element.Kind,
                element.Title,
                element.Explanation,
                JsonSerializer.Serialize(element, VisualData.Json),
                element.ApproximateValues,
                element.ContinuesFromPreviousPage,
                model,
                PromptLibrary.Visual.Id,
                clock.GetUtcNow()));
        }

        if (!string.IsNullOrWhiteSpace(result.UnreadableReason) && ordinal == 0)
        {
            page.VisualFailed("A IA não conseguiu ler esta página: " + result.UnreadableReason);
        }
        else
        {
            page.VisualDone();
        }
    }

    private async Task<byte[]?> ReadImageAsync(string storageKey, int page, CancellationToken ct)
    {
        await using var stored = await storage.OpenReadAsync(PageImages.Key(storageKey, page), null, ct);
        if (stored is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await stored.Content.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
