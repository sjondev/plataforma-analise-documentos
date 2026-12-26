using System.Text.Json;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Study;

/// <summary>Destaques e anotações do leitor, presos ao trecho do PDF.</summary>
public sealed class HighlightService(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    public const int MaxPerDocument = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<HighlightResponse>> ListAsync(Guid documentId, int? page, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureDocumentAsync(documentId, ownerId, ct);
        var query = db.Highlights.AsNoTracking().Where(h => h.DocumentId == documentId && h.OwnerId == ownerId);
        if (page is not null)
        {
            query = query.Where(h => h.Page == page);
        }

        var rows = await query.OrderBy(h => h.Page).ThenBy(h => h.CreatedAt).Take(MaxPerDocument).ToListAsync(ct);
        return rows.Select(ToResponse).ToList();
    }

    public async Task<HighlightResponse> CreateAsync(Guid documentId, CreateHighlightRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.AsNoTracking().Where(d => d.Id == documentId && d.OwnerId == ownerId)
            .Select(d => new { d.PageCount }).SingleOrDefaultAsync(ct) ?? throw DocumentErrors.NotFound();
        if (document.PageCount is null || request.Page > document.PageCount)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["page"] = ["Página fora do documento."] });
        }

        if (await db.Highlights.CountAsync(h => h.DocumentId == documentId, ct) >= MaxPerDocument)
        {
            throw new ConflictException($"Este documento já tem {MaxPerDocument} destaques. Apague alguns para criar novos.");
        }

        var rects = request.Rects is { Count: > 0 }
            ? JsonSerializer.Serialize(request.Rects.Select(r => new HighlightRect(Round(r.X), Round(r.Y), Round(r.W), Round(r.H))), Json)
            : null;
        var highlight = new Highlight(documentId, ownerId, request.Page, rects, request.Quote, request.Color, request.Note, clock.GetUtcNow());
        db.Highlights.Add(highlight);
        await db.SaveChangesAsync(ct);
        return ToResponse(highlight);
    }

    public async Task<HighlightResponse> UpdateAsync(Guid documentId, Guid id, UpdateHighlightRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var highlight = await FindAsync(documentId, id, ct);
        if (highlight.RectsJson is null && string.IsNullOrWhiteSpace(request.Note))
        {
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["note"] = ["Uma anotação de página precisa de texto."] });
        }

        highlight.Update(request.Color, request.Note, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return ToResponse(highlight);
    }

    public async Task DeleteAsync(Guid documentId, Guid id, CancellationToken ct)
    {
        var highlight = await FindAsync(documentId, id, ct);
        db.Highlights.Remove(highlight);
        await db.SaveChangesAsync(ct);
    }

    internal static HighlightResponse ToResponse(Highlight h) => new(
        h.Id,
        h.DocumentId,
        h.Page,
        h.RectsJson is null ? [] : JsonSerializer.Deserialize<List<HighlightRect>>(h.RectsJson, Json) ?? [],
        h.Quote,
        h.Color,
        h.Note,
        h.CreatedAt,
        h.UpdatedAt);

    private static double Round(double value) => Math.Round(Math.Clamp(value, 0, 1), 5);

    private async Task<Highlight> FindAsync(Guid documentId, Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Highlights.SingleOrDefaultAsync(h => h.Id == id && h.DocumentId == documentId && h.OwnerId == ownerId, ct)
            ?? throw new NotFoundException("Destaque não encontrado.");
    }

    private async Task EnsureDocumentAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.NotFound();
        }
    }
}
