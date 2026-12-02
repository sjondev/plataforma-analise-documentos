using System.Security.Cryptography;
using System.Text;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>
/// Executa os modos de análise. Documento que cabe no contexto do modelo vai inteiro (todas as páginas);
/// documento maior passa por resumo hierárquico: partes → resumos (guardados) → resumo dos resumos → análise.
/// Nada é cortado: toda página entra em alguma parte. O resultado fica em cache por hash do arquivo + versão do prompt.
/// </summary>
public sealed class AnalysisRunner(IAppDbContext db, IAiGateway ai, IAiResultCache cache, TimeProvider clock)
{
    /// <summary>Até este tamanho (em caracteres) o documento vai inteiro numa chamada (~150 mil tokens).</summary>
    public const int DirectLimitChars = 520_000;

    /// <summary>Tamanho de cada parte no resumo hierárquico (~45 mil tokens).</summary>
    public const int PartChars = 160_000;

    public const int FinalMaxTokens = 16000;
    public const int PartMaxTokens = 8000;

    public async Task RunAsync(Guid analysisId, Guid ownerId, Func<DocumentAnalysis, int, string, Task> onProgress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        var analysis = await db.DocumentAnalyses.SingleOrDefaultAsync(a => a.Id == analysisId && a.OwnerId == ownerId, ct);
        if (analysis is null || analysis.Status == AnalysisStatus.Done)
        {
            return;
        }

        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == analysis.DocumentId && d.OwnerId == ownerId, ct);
        if (document is null || document.Status != DocumentStatus.Ready)
        {
            analysis.Fail("O documento não está pronto para análise.", clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await onProgress(analysis, 100, "Falhou");
            return;
        }

        analysis.Start();
        await db.SaveChangesAsync(ct);
        await onProgress(analysis, 2, "Preparando o documento");

        if (!ai.Status.Configured)
        {
            await FailAsync(analysis, AiErrors.NotConfigured().Message, onProgress, ct);
            return;
        }

        var cacheKey = CacheKey(document, analysis);
        var cached = await cache.GetAsync(cacheKey, ct);
        if (cached is not null)
        {
            analysis.Complete(cached, ai.Status.Model!, PromptLibrary.Analysis.Id, fromCache: true, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await onProgress(analysis, 100, "Pronto");
            return;
        }

        try
        {
            var pages = await LoadPagesAsync(document.Id, ct);
            var content = await BuildContentAsync(document, pages, analysis, onProgress, ct);
            await onProgress(analysis, 85, "Escrevendo a análise");

            var request = new AiRequest(
                ownerId,
                "analysis",
                PromptLibrary.AnalysisSystem(analysis.Mode),
                [new AiText(content + Instruction(analysis))],
                FinalMaxTokens,
                document.Id);
            var result = await ai.CompleteAsync(request, ct);
            var text = result.Truncated ? result.Text + "\n\n> A resposta foi cortada por ter atingido o tamanho máximo." : result.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new AiInvalidOutputException("A IA devolveu uma resposta vazia.");
            }

            analysis.Complete(text, result.Model, PromptLibrary.Analysis.Id, fromCache: false, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await cache.SetAsync(cacheKey, text, ct);
            await onProgress(analysis, 100, "Pronto");
        }
        catch (Exception e) when (e is QuotaExceededException or ServiceUnavailableException)
        {
            await FailAsync(analysis, e.Message, onProgress, ct);
        }
        catch (AiRefusedException e)
        {
            await FailAsync(analysis, e.Message, onProgress, ct);
        }
        catch (AiInvalidOutputException e)
        {
            await FailAsync(analysis, e.Message, onProgress, ct);
        }
    }

    /// <summary>Conteúdo que vai para a chamada final: o documento inteiro ou os resumos de todas as partes.</summary>
    private async Task<string> BuildContentAsync(
        Document document,
        IReadOnlyList<PageText> pages,
        DocumentAnalysis analysis,
        Func<DocumentAnalysis, int, string, Task> onProgress,
        CancellationToken ct)
    {
        var header = $"<documento titulo=\"{PromptSafety.Attribute(document.Title)}\" paginas=\"{document.PageCount}\">\n";
        var full = string.Join("\n", pages.Select(p => p.Rendered));
        if (full.Length <= DirectLimitChars)
        {
            return header + full + "\n</documento>";
        }

        // Nível 1: partes de páginas consecutivas.
        var parts = Group(pages.Select(p => (p.Number, p.Number, p.Rendered)).ToList(), PartChars);
        var level = 1;
        while (true)
        {
            var summaries = new List<(int From, int To, string Text)>();
            for (var i = 0; i < parts.Count; i++)
            {
                var (from, to, text) = parts[i];
                summaries.Add((from, to, await SummarizePartAsync(document, level, i, from, to, text, ct)));
                var percent = 5 + (int)(75.0 * (i + 1) / parts.Count / level);
                await onProgress(analysis, Math.Min(80, percent), $"Resumindo páginas {from} a {to}");
            }

            var joined = string.Join("\n", summaries.Select(s => $"<resumo paginas=\"{s.From}-{s.To}\">\n{PromptSafety.Escape(s.Text)}\n</resumo>"));
            if (joined.Length <= DirectLimitChars || summaries.Count == 1)
            {
                return header + "O documento é longo; abaixo estão os resumos completos de todas as partes, em ordem.\n" + joined + "\n</documento>";
            }

            parts = Group(summaries.Select(s => (s.From, s.To, $"<resumo paginas=\"{s.From}-{s.To}\">\n{PromptSafety.Escape(s.Text)}\n</resumo>")).ToList(), PartChars);
            level++;
        }
    }

    private async Task<string> SummarizePartAsync(Document document, int level, int ordinal, int from, int to, string content, CancellationToken ct)
    {
        var model = ai.Status.Model!;
        var existing = await db.SectionSummaries.AsNoTracking()
            .Where(s => s.DocumentId == document.Id && s.Level == level && s.Ordinal == ordinal && s.PageStart == from && s.PageEnd == to
                && s.PromptVersion == PromptLibrary.SummarizePart.Id && s.Model == model)
            .Select(s => s.Text)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return existing;
        }

        var request = new AiRequest(
            document.OwnerId,
            "summary",
            PromptLibrary.System(PromptLibrary.SummarizePart),
            [new AiText($"<documento titulo=\"{PromptSafety.Attribute(document.Title)}\" parte=\"páginas {from} a {to}\">\n{content}\n</documento>")],
            PartMaxTokens,
            document.Id);
        var result = await ai.CompleteAsync(request, ct);
        db.SectionSummaries.Add(new SectionSummary(document.Id, level, ordinal, from, to, null, result.Text, result.Model, PromptLibrary.SummarizePart.Id, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
        return result.Text;
    }

    private async Task<List<PageText>> LoadPagesAsync(Guid documentId, CancellationToken ct)
    {
        var pages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == documentId).OrderBy(p => p.Number)
            .Select(p => new { p.Number, p.Text, p.Status, p.TextSource, p.Limitation, p.VisualStatus, p.VisualLimitation })
            .ToListAsync(ct);
        var elements = (await db.PageElements.AsNoTracking().Where(e => e.DocumentId == documentId)
                .OrderBy(e => e.PageNumber).ThenBy(e => e.Ordinal).ToListAsync(ct))
            .ToLookup(e => e.PageNumber);

        return pages.Select(p =>
        {
            var notes = new List<string>();
            if (p.Status != PageStatus.Done && p.Limitation is not null)
            {
                notes.Add(p.Limitation);
            }
            else if (p.TextSource == TextSource.Ocr)
            {
                notes.Add("texto obtido por OCR, pode ter erros");
            }

            if (p.VisualStatus is PageVisualStatus.Failed or PageVisualStatus.Unavailable && p.VisualLimitation is not null)
            {
                notes.Add(p.VisualLimitation);
            }

            var sb = new StringBuilder(PromptSafety.Page(p.Number, p.Text, notes.Count == 0 ? null : string.Join(" ", notes)));
            foreach (var e in elements[p.Number])
            {
                sb.Append("\n<elemento pagina=\"").Append(p.Number).Append("\">\n").Append(PromptSafety.Escape(ElementText.For(e))).Append("\n</elemento>");
            }

            return new PageText(p.Number, sb.ToString());
        }).ToList();
    }

    private static List<(int From, int To, string Text)> Group(List<(int From, int To, string Text)> items, int maxChars)
    {
        var groups = new List<(int, int, string)>();
        var sb = new StringBuilder();
        int? from = null;
        var to = 0;
        foreach (var (f, t, text) in items)
        {
            if (sb.Length > 0 && sb.Length + text.Length > maxChars)
            {
                groups.Add((from!.Value, to, sb.ToString()));
                sb.Clear();
                from = null;
            }

            from ??= f;
            to = t;
            sb.Append(text).Append('\n');
        }

        if (sb.Length > 0)
        {
            groups.Add((from!.Value, to, sb.ToString()));
        }

        return groups;
    }

    private static string Instruction(DocumentAnalysis analysis) => analysis.Mode == AnalysisMode.Custom
        ? $"\n\n<pedido>\n{PromptSafety.Escape(analysis.Instruction)}\n</pedido>"
        : string.Empty;

    /// <summary>Inclui a situação da análise visual: quando gráficos e tabelas ficam prontos, a análise é refeita.</summary>
    private string CacheKey(Document document, DocumentAnalysis analysis)
    {
        var instruction = analysis.Instruction is null
            ? "-"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(analysis.Instruction.Trim().ToLowerInvariant())))[..16];
        return $"analysis:{document.Sha256}:{document.VisualStatus}:{analysis.Mode}:{instruction}:{PromptLibrary.Analysis.Id}:{PromptLibrary.SummarizePart.Id}:{PromptLibrary.Visual.Id}:{ai.Status.Provider}:{ai.Status.Model}";
    }

    private async Task FailAsync(DocumentAnalysis analysis, string reason, Func<DocumentAnalysis, int, string, Task> onProgress, CancellationToken ct)
    {
        analysis.Fail(reason, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await onProgress(analysis, 100, "Falhou");
    }

    private sealed record PageText(int Number, string Rendered);
}
