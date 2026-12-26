using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Analysis;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Dashboard;

/// <summary>Painel inicial: números reais da biblioteca, leitura, estudo e IA. Nada é estimado.</summary>
public sealed class DashboardService(IAppDbContext db, ICurrentUser currentUser, HistoryService history, IAiGateway ai, IAiBudget budget, TimeProvider clock)
{
    public async Task<DashboardResponse> GetAsync(CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var now = clock.GetUtcNow();
        var documents = db.Documents.AsNoTracking().Where(d => d.OwnerId == ownerId);

        var byStatus = (await documents.GroupBy(d => d.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .Select(g => new StatusCount(g.Key.ToString(), g.Count)).OrderBy(s => s.Status, StringComparer.Ordinal).ToList();
        var totals = await documents.GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Favorites = g.Count(d => d.IsFavorite), Bytes = g.Sum(d => d.SizeBytes), Pages = g.Sum(d => (long?)d.PageCount) ?? 0 })
            .SingleOrDefaultAsync(ct);

        var reading = (await db.ReadingProgress.AsNoTracking().Where(r => r.OwnerId == ownerId)
                .Join(documents, r => r.DocumentId, d => d.Id, (r, d) => new { r.DocumentId, d.Title, r.CurrentPage, d.PageCount, r.MaxPageReached, r.UpdatedAt })
                .Where(r => r.PageCount != null && r.PageCount > 0)
                .OrderByDescending(r => r.UpdatedAt).Take(5).ToListAsync(ct))
            .Select(r => new ReadingItem(r.DocumentId, r.Title, r.CurrentPage, r.PageCount!.Value, r.MaxPageReached,
                (int)Math.Round(Math.Min(r.MaxPageReached, r.PageCount!.Value) * 100.0 / r.PageCount!.Value), r.UpdatedAt))
            .ToList();

        var cards = db.Flashcards.AsNoTracking().Where(f => f.OwnerId == ownerId);
        var weekAgo = now.AddDays(-7);
        var monthAgo = now.AddDays(-30);
        var attempts = await db.QuizAttempts.AsNoTracking().Where(a => a.OwnerId == ownerId && a.CompletedAt >= monthAgo)
            .Select(a => new { a.Correct, a.Total }).ToListAsync(ct);
        var study = new StudyTotals(
            await cards.CountAsync(ct),
            await cards.CountAsync(f => f.DueAt <= now, ct),
            await cards.CountAsync(f => f.LastReviewedAt >= weekAgo, ct),
            await db.Quizzes.CountAsync(q => q.OwnerId == ownerId, ct),
            attempts.Count,
            attempts.Count == 0 ? null : (int)Math.Round(attempts.Sum(a => a.Total == 0 ? 0 : a.Correct * 100.0 / a.Total) / attempts.Count),
            await db.Highlights.CountAsync(h => h.OwnerId == ownerId, ct));

        var usage = await budget.SummaryAsync(ownerId, ct);
        var aiTotals = new AiTotals(
            ai.Status.Configured,
            usage.SpentThisMonthUsd,
            usage.MonthlyLimitUsd,
            await db.DocumentAnalyses.CountAsync(a => a.OwnerId == ownerId && a.Status == AnalysisStatus.Done, ct),
            await db.Comparisons.CountAsync(c => c.OwnerId == ownerId && c.Status == AnalysisStatus.Done, ct),
            await db.Conversations.CountAsync(c => c.OwnerId == ownerId, ct));

        var recent = (await history.CollectAsync(ownerId, 8, DateTimeOffset.MaxValue, ct)).OrderByDescending(i => i.At).Take(8).ToList();
        return new DashboardResponse(totals?.Count ?? 0, byStatus, totals?.Favorites ?? 0, totals?.Bytes ?? 0, totals?.Pages ?? 0, reading, study, aiTotals, recent);
    }
}
