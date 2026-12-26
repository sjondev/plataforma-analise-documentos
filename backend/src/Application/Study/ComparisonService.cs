using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Study;

/// <summary>Pedidos de comparação entre documentos do usuário.</summary>
public sealed class ComparisonService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IAiGateway ai,
    IAiBudget budget,
    IMessagePublisher publisher,
    TimeProvider clock)
{
    public async Task<ComparisonResponse> CreateAsync(CreateComparisonRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var ids = request.DocumentIds.Distinct().ToList();
        var documents = await db.Documents.AsNoTracking().Where(d => ids.Contains(d.Id) && d.OwnerId == ownerId)
            .Select(d => new { d.Id, d.Status }).ToListAsync(ct);
        if (documents.Count != ids.Count)
        {
            throw DocumentErrors.NotFound();
        }

        if (documents.Any(d => d.Status != DocumentStatus.Ready))
        {
            throw new ConflictException("Todos os documentos precisam ter terminado o processamento.");
        }

        if (!ai.Status.Configured)
        {
            throw AiErrors.NotConfigured();
        }

        await budget.EnsureAvailableAsync(ownerId, ct);
        if (await db.Comparisons.CountAsync(c => c.OwnerId == ownerId && (c.Status == AnalysisStatus.Queued || c.Status == AnalysisStatus.Running), ct) >= 3)
        {
            throw new ConflictException("Você já tem 3 comparações em andamento. Aguarde alguma terminar.");
        }

        var comparison = new Comparison(ownerId, ids, request.Instruction, clock.GetUtcNow());
        db.Comparisons.Add(comparison);
        await publisher.PublishAsync(new RunComparison(comparison.Id, ownerId), ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(comparison.Id, ct);
    }

    public async Task<IReadOnlyList<ComparisonResponse>> ListAsync(CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var rows = await db.Comparisons.AsNoTracking().Include(c => c.Documents).Where(c => c.OwnerId == ownerId)
            .OrderByDescending(c => c.CreatedAt).Take(50).ToListAsync(ct);
        var titles = await TitlesAsync(rows.SelectMany(r => r.Documents.Select(d => d.DocumentId)), ownerId, ct);
        return rows.Select(r => ToResponse(r, titles, includeResult: false)).ToList();
    }

    public async Task<ComparisonResponse> GetAsync(Guid id, CancellationToken ct)
    {
        var comparison = await FindAsync(id, ct);
        var titles = await TitlesAsync(comparison.Documents.Select(d => d.DocumentId), comparison.OwnerId, ct);
        return ToResponse(comparison, titles, includeResult: true);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var comparison = await FindAsync(id, ct);
        db.Comparisons.Remove(comparison);
        await db.SaveChangesAsync(ct);
    }

    internal async Task<Comparison> FindAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Comparisons.Include(c => c.Documents).SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == ownerId, ct)
            ?? throw new NotFoundException("Comparação não encontrada.");
    }

    internal async Task<Dictionary<Guid, string>> TitlesAsync(IEnumerable<Guid> ids, Guid ownerId, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Documents.AsNoTracking().Where(d => list.Contains(d.Id) && d.OwnerId == ownerId)
            .ToDictionaryAsync(d => d.Id, d => d.Title, ct);
    }

    internal static ComparisonResponse ToResponse(Comparison c, IReadOnlyDictionary<Guid, string> titles, bool includeResult) => new(
        c.Id,
        c.Documents.OrderBy(d => d.Ordinal).Select(d => new ComparisonDocumentResponse(d.DocumentId, $"D{d.Ordinal}", titles.GetValueOrDefault(d.DocumentId))).ToList(),
        c.Instruction,
        c.Status.ToString(),
        includeResult ? c.Result : null,
        c.FailureReason,
        c.Model,
        c.PromptVersion,
        c.FromCache,
        c.CreatedAt,
        c.CompletedAt);
}
