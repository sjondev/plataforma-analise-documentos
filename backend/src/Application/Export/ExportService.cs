using System.Globalization;
using System.Text;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Application.Study;
using AnaliseDocumentos.Domain.Analysis;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Export;

public enum ExportFormat
{
    Md,
    Pdf,
}

public sealed record ExportedFile(byte[] Content, string ContentType, string FileName);

/// <summary>Gera um PDF simples (texto com títulos, listas e tabelas) a partir de Markdown.</summary>
public interface IPdfExporter
{
    byte[] Render(string title, string markdown);
}

/// <summary>Exporta análises e comparações em Markdown ou PDF, com a origem (documento, modelo, versão do prompt).</summary>
public sealed class ExportService(IAppDbContext db, ICurrentUser currentUser, IPdfExporter pdf, ComparisonService comparisons)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public async Task<ExportedFile> ExportAnalysisAsync(Guid documentId, Guid analysisId, ExportFormat format, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var row = await db.DocumentAnalyses.AsNoTracking()
            .Where(a => a.Id == analysisId && a.DocumentId == documentId && a.OwnerId == ownerId)
            .Join(db.Documents, a => a.DocumentId, d => d.Id, (a, d) => new { Analysis = a, d.Title })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Análise não encontrada.");
        var a = row.Analysis;
        if (a.Status != AnalysisStatus.Done || a.Result is null)
        {
            throw new ConflictException("A análise ainda não terminou.");
        }

        var title = $"{ModeLabel(a.Mode)}: {row.Title}";
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(title).AppendLine();
        sb.Append("- Documento: ").AppendLine(row.Title);
        if (a.Instruction is not null)
        {
            sb.Append(a.Mode == AnalysisMode.Study ? "- Assunto: " : "- Pedido: ").AppendLine(a.Instruction.ReplaceLineEndings(" "));
        }

        AppendFooter(sb, a.CompletedAt ?? a.CreatedAt, a.Model, a.PromptVersion);
        sb.AppendLine().AppendLine(a.Result.Trim()).AppendLine();
        return Build(title, sb.ToString(), format, $"{ModeLabel(a.Mode)} - {row.Title}");
    }

    public async Task<ExportedFile> ExportComparisonAsync(Guid comparisonId, ExportFormat format, CancellationToken ct)
    {
        var c = await comparisons.FindAsync(comparisonId, ct);
        if (c.Status != AnalysisStatus.Done || c.Result is null)
        {
            throw new ConflictException("A comparação ainda não terminou.");
        }

        var titles = await comparisons.TitlesAsync(c.Documents.Select(d => d.DocumentId), c.OwnerId, ct);
        var sb = new StringBuilder("# Comparação de documentos\n\n");
        foreach (var d in c.Documents.OrderBy(d => d.Ordinal))
        {
            sb.Append("- D").Append(d.Ordinal).Append(": ").AppendLine(titles.GetValueOrDefault(d.DocumentId, "(documento apagado)"));
        }

        if (c.Instruction is not null)
        {
            sb.Append("- Foco: ").AppendLine(c.Instruction.ReplaceLineEndings(" "));
        }

        AppendFooter(sb, c.CompletedAt ?? c.CreatedAt, c.Model, c.PromptVersion);
        sb.AppendLine().AppendLine(c.Result.Trim()).AppendLine();
        return Build("Comparação de documentos", sb.ToString(), format, "Comparação - " + string.Join(" x ", titles.Values.Take(3)));
    }

    internal static string ModeLabel(AnalysisMode mode) => mode switch
    {
        AnalysisMode.Quick => "Resumo rápido",
        AnalysisMode.Detailed => "Resumo detalhado",
        AnalysisMode.Executive => "Resumo executivo",
        AnalysisMode.Technical => "Análise técnica",
        AnalysisMode.Critical => "Análise crítica",
        AnalysisMode.Custom => "Análise personalizada",
        AnalysisMode.Study => "Material de estudo",
        _ => "Análise",
    };

    /// <summary>Nome de arquivo seguro (sem barras, aspas nem caracteres de controle).</summary>
    internal static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['"', '\'', '/', '\\', ':', '*', '?', '<', '>', '|']).ToHashSet();
        var clean = new string(name.Where(ch => !char.IsControl(ch) && !invalid.Contains(ch)).ToArray()).Trim();
        if (clean.Length > 120)
        {
            clean = clean[..120].Trim();
        }

        return clean.Length == 0 ? "exportacao" : clean;
    }

    private static void AppendFooter(StringBuilder sb, DateTimeOffset when, string? model, string? prompt)
    {
        sb.Append("- Gerado em: ").AppendLine(when.ToOffset(TimeSpan.FromHours(-3)).ToString("dd/MM/yyyy HH:mm", PtBr) + " (horário de Brasília)");
        sb.Append("- Modelo de IA: ").Append(model ?? "-").Append(" · prompt ").AppendLine(prompt ?? "-");
        sb.AppendLine().AppendLine("> Conteúdo gerado por IA a partir do documento. Confira as páginas citadas antes de usar em decisões importantes.");
    }

    private ExportedFile Build(string title, string markdown, ExportFormat format, string fileBase)
    {
        var name = SafeFileName(fileBase);
        return format == ExportFormat.Pdf
            ? new ExportedFile(pdf.Render(title, markdown), "application/pdf", name + ".pdf")
            : new ExportedFile(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(markdown)).ToArray(), "text/markdown; charset=utf-8", name + ".md");
    }
}
