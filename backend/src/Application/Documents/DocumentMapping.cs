using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Documents;

internal static class DocumentMapping
{
    /// <summary>Projeção feita no banco (sem carregar o texto das páginas).</summary>
    public static IQueryable<DocumentRow> ToRows(this IQueryable<Document> query, IAppDbContext db) =>
        query.Select(d => new DocumentRow
        {
            Id = d.Id,
            Title = d.Title,
            OriginalFileName = d.OriginalFileName,
            SizeBytes = d.SizeBytes,
            Status = d.Status,
            Stage = d.Stage,
            PageCount = d.PageCount,
            PagesProcessed = d.PagesProcessed,
            PagesWithoutText = d.Pages.Count(p => p.Status == PageStatus.NoText),
            FailureReason = d.FailureReason,
            FolderId = d.FolderId,
            CategoryId = d.CategoryId,
            IsFavorite = d.IsFavorite,
            Tags = db.Tags.Where(t => d.Tags.Any(dt => dt.TagId == t.Id)).OrderBy(t => t.Name).Select(t => t.Name).ToList(),
            CreatedAt = d.CreatedAt,
            UpdatedAt = d.UpdatedAt,
            LastOpenedAt = d.LastOpenedAt,
            ProcessedAt = d.ProcessedAt,
            PagesFromOcr = d.Pages.Count(p => p.TextSource == TextSource.Ocr),
            IndexStatus = d.IndexStatus,
            VisualStatus = d.VisualStatus,
            VisualStatusReason = d.VisualStatusReason,
        });

    public static DocumentResponse ToResponse(this DocumentRow r) => new(
        r.Id,
        r.Title,
        r.OriginalFileName,
        r.SizeBytes,
        r.Status.ToString(),
        r.Stage.ToString(),
        r.PageCount,
        r.PagesProcessed,
        Percent(r.Status, r.PagesProcessed, r.PageCount),
        r.PagesWithoutText,
        r.FailureReason,
        r.FolderId,
        r.CategoryId,
        r.IsFavorite,
        r.Tags,
        r.CreatedAt,
        r.UpdatedAt,
        r.LastOpenedAt,
        r.ProcessedAt,
        r.PagesFromOcr,
        r.IndexStatus.ToString(),
        r.VisualStatus.ToString(),
        r.VisualStatusReason);

    public static async Task<DocumentResponse> LoadResponseAsync(this IAppDbContext db, Guid ownerId, Guid id, CancellationToken ct)
    {
        var row = await db.Documents.AsNoTracking().Where(d => d.Id == id && d.OwnerId == ownerId).ToRows(db).SingleOrDefaultAsync(ct)
            ?? throw DocumentErrors.NotFound();
        return row.ToResponse();
    }

    private static int Percent(DocumentStatus status, int processed, int? count) =>
        status == DocumentStatus.Ready ? 100 : count is > 0 ? (int)Math.Floor(processed * 100.0 / count.Value) : 0;
}

internal sealed class DocumentRow
{
    public Guid Id { get; init; }

    public string Title { get; init; } = string.Empty;

    public string OriginalFileName { get; init; } = string.Empty;

    public long SizeBytes { get; init; }

    public DocumentStatus Status { get; init; }

    public ProcessingStage Stage { get; init; }

    public int? PageCount { get; init; }

    public int PagesProcessed { get; init; }

    public int PagesWithoutText { get; init; }

    public string? FailureReason { get; init; }

    public Guid? FolderId { get; init; }

    public Guid? CategoryId { get; init; }

    public bool IsFavorite { get; init; }

    public List<string> Tags { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset? LastOpenedAt { get; init; }

    public DateTimeOffset? ProcessedAt { get; init; }

    public int PagesFromOcr { get; init; }

    public IndexStatus IndexStatus { get; init; }

    public VisualAnalysisStatus VisualStatus { get; init; }

    public string? VisualStatusReason { get; init; }
}

public static class DocumentErrors
{
    public static Common.Errors.NotFoundException NotFound() => new("Documento não encontrado.");

    public static Common.Errors.NotFoundException FolderNotFound() => new("Pasta não encontrada.");

    public static Common.Errors.NotFoundException CategoryNotFound() => new("Categoria não encontrada.");
}
