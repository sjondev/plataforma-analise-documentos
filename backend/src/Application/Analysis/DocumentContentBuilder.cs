using System.Text;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>
/// Monta o conteúdo de um documento para a IA: todas as páginas (texto + gráficos/tabelas interpretados + limitações),
/// ou, se não couber no limite, resumos hierárquicos de todas as partes (guardados para reaproveitar).
/// Nada é cortado: toda página entra em alguma parte. Usado por análises, estudo e comparação.
/// </summary>
public sealed class DocumentContentBuilder(IAppDbContext db, IAiGateway ai, TimeProvider clock)
{
    /// <summary>Até este tamanho (em caracteres) o documento vai inteiro numa chamada (~150 mil tokens).</summary>
    public const int DirectLimitChars = 520_000;

    /// <summary>Tamanho de cada parte no resumo hierárquico (~45 mil tokens).</summary>
    public const int PartChars = 160_000;

    public const int PartMaxTokens = 8000;

    /// <summary>
    /// Conteúdo pronto para a chamada final, dentro de &lt;documento&gt;. <paramref name="onProgress"/> recebe a fração
    /// (0 a 1) dos resumos de partes já feitos e a etapa atual; só é chamado para documentos longos.
    /// </summary>
    public async Task<string> BuildAsync(
        Document document,
        int limitChars,
        Func<double, string, Task> onProgress,
        CancellationToken ct,
        string? extraAttributes = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(onProgress);
        var pages = await LoadPagesAsync(document.Id, ct);
        var header = $"<documento titulo=\"{PromptSafety.Attribute(document.Title)}\" paginas=\"{document.PageCount}\"{extraAttributes}>\n";
        var full = string.Join("\n", pages.Select(p => p.Rendered));
        if (full.Length <= limitChars)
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
                await onProgress((double)(i + 1) / parts.Count / level, $"Resumindo páginas {from} a {to}");
            }

            var joined = string.Join("\n", summaries.Select(s => $"<resumo paginas=\"{s.From}-{s.To}\">\n{PromptSafety.Escape(s.Text)}\n</resumo>"));
            if (joined.Length <= limitChars || summaries.Count == 1)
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

    private sealed record PageText(int Number, string Rendered);
}
