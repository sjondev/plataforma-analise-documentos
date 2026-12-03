using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Export;
using AnaliseDocumentos.Domain.Analysis;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Dashboard;

/// <summary>
/// Histórico de estudo e análise, montado a partir do que já está guardado (progresso de leitura, análises, conversas,
/// flashcards, questionários, comparações e destaques), sem um registro paralelo que poderia divergir.
/// Revisões de flashcards e destaques aparecem agrupados por documento e dia.
/// </summary>
public sealed class HistoryService(IAppDbContext db, ICurrentUser currentUser)
{
    public const int MaxLimit = 100;

    public async Task<HistoryResponse> ListAsync(int limit, DateTimeOffset? before, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, MaxLimit);
        var items = await CollectAsync(currentUser.RequiredId, limit, before ?? DateTimeOffset.MaxValue, ct);
        var page = items.OrderByDescending(i => i.At).Take(limit).ToList();
        return new HistoryResponse(page, page.Count == limit ? page[^1].At : null);
    }

    internal async Task<List<ActivityItem>> CollectAsync(Guid ownerId, int limit, DateTimeOffset before, CancellationToken ct)
    {
        var titles = db.Documents.Where(d => d.OwnerId == ownerId);
        var items = new List<ActivityItem>();

        items.AddRange((await db.ReadingProgress.AsNoTracking().Where(r => r.OwnerId == ownerId && r.UpdatedAt < before)
                .Join(titles, r => r.DocumentId, d => d.Id, (r, d) => new { r.DocumentId, d.Title, r.CurrentPage, d.PageCount, r.UpdatedAt })
                .OrderByDescending(r => r.UpdatedAt).Take(limit).ToListAsync(ct))
            .Select(r => new ActivityItem(ActivityKind.Reading, r.UpdatedAt, $"Leu até a página {r.CurrentPage}" + (r.PageCount is > 0 ? $" de {r.PageCount}" : string.Empty),
                r.DocumentId, r.Title, null, r.CurrentPage, null)));

        items.AddRange((await db.DocumentAnalyses.AsNoTracking()
                .Where(a => a.OwnerId == ownerId && a.Status == AnalysisStatus.Done && a.CompletedAt != null && a.CompletedAt < before)
                .Join(titles, a => a.DocumentId, d => d.Id, (a, d) => new { a.Id, a.DocumentId, d.Title, a.Mode, a.CompletedAt })
                .OrderByDescending(a => a.CompletedAt).Take(limit).ToListAsync(ct))
            .Select(a => new ActivityItem(ActivityKind.Analysis, a.CompletedAt!.Value, ExportService.ModeLabel(a.Mode), a.DocumentId, a.Title, a.Id, null, null)));

        items.AddRange((await db.Conversations.AsNoTracking().Where(c => c.OwnerId == ownerId && c.UpdatedAt < before)
                .OrderByDescending(c => c.UpdatedAt).Take(limit)
                .Select(c => new { c.Id, c.Title, c.UpdatedAt, DocumentId = c.Documents.Select(d => (Guid?)d.DocumentId).FirstOrDefault() })
                .ToListAsync(ct))
            .Select(c => new ActivityItem(ActivityKind.Chat, c.UpdatedAt, $"Conversa: {c.Title}", c.DocumentId, null, c.Id, null, null)));

        items.AddRange((await db.StudyGenerations.AsNoTracking()
                .Where(g => g.OwnerId == ownerId && g.Status == AnalysisStatus.Done && g.Kind == Domain.Study.StudyGenerationKind.Flashcards && g.CompletedAt != null && g.CompletedAt < before)
                .Join(titles, g => g.DocumentId, d => d.Id, (g, d) => new { g.Id, g.DocumentId, d.Title, g.Created, g.CompletedAt })
                .OrderByDescending(g => g.CompletedAt).Take(limit).ToListAsync(ct))
            .Select(g => new ActivityItem(ActivityKind.FlashcardsCreated, g.CompletedAt!.Value, $"{g.Created} flashcards criados", g.DocumentId, g.Title, g.Id, null, g.Created)));

        // Cada revisão fica registrada (FlashcardReviews); o histórico junta por documento e dia e diz quantas lembrou.
        var reviews = await db.FlashcardReviews.AsNoTracking().Where(r => r.OwnerId == ownerId && r.ReviewedAt < before)
            .OrderByDescending(r => r.ReviewedAt).Take(limit * 50)
            .Select(r => new { r.DocumentId, r.ReviewedAt, Remembered = r.Grade != Domain.Study.ReviewGrade.Again })
            .ToListAsync(ct);
        items.AddRange(await GroupReviewsByDayAsync(reviews.Select(r => (r.DocumentId, r.ReviewedAt, r.Remembered)), ownerId, ct));

        items.AddRange((await db.QuizAttempts.AsNoTracking().Where(a => a.OwnerId == ownerId && a.CompletedAt < before)
                .Join(db.Quizzes, a => a.QuizId, q => q.Id, (a, q) => new { a.QuizId, a.DocumentId, q.Title, a.Correct, a.Total, a.CompletedAt })
                .OrderByDescending(a => a.CompletedAt).Take(limit).ToListAsync(ct))
            .Select(a => new ActivityItem(ActivityKind.Quiz, a.CompletedAt, $"{a.Title}: acertou {a.Correct} de {a.Total}", a.DocumentId, null, a.QuizId, null, a.Correct)));

        items.AddRange((await db.Comparisons.AsNoTracking()
                .Where(c => c.OwnerId == ownerId && c.Status == AnalysisStatus.Done && c.CompletedAt != null && c.CompletedAt < before)
                .OrderByDescending(c => c.CompletedAt).Take(limit)
                .Select(c => new { c.Id, c.CompletedAt, Count = c.Documents.Count })
                .ToListAsync(ct))
            .Select(c => new ActivityItem(ActivityKind.Comparison, c.CompletedAt!.Value, $"Comparação de {c.Count} documentos", null, null, c.Id, null, c.Count)));

        var highlights = await db.Highlights.AsNoTracking().Where(h => h.OwnerId == ownerId && h.CreatedAt < before)
            .OrderByDescending(h => h.CreatedAt).Take(limit * 20)
            .Select(h => new { h.DocumentId, h.CreatedAt })
            .ToListAsync(ct);
        items.AddRange(await GroupByDayAsync(highlights.Select(h => (h.DocumentId, h.CreatedAt)), ActivityKind.Highlights, n => n == 1 ? "1 destaque ou anotação" : $"{n} destaques e anotações", ownerId, ct));

        // Preenche o título dos documentos que faltam (conversas, questionários).
        var missing = items.Where(i => i.DocumentId is not null && i.DocumentTitle is null).Select(i => i.DocumentId!.Value).Distinct().ToList();
        if (missing.Count > 0)
        {
            var map = await titles.Where(d => missing.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Title, ct);
            items = items.Select(i => i.DocumentId is { } id && i.DocumentTitle is null ? i with { DocumentTitle = map.GetValueOrDefault(id) } : i).ToList();
        }

        return items;
    }

    private async Task<IEnumerable<ActivityItem>> GroupReviewsByDayAsync(IEnumerable<(Guid DocumentId, DateTimeOffset At, bool Remembered)> rows, Guid ownerId, CancellationToken ct)
    {
        var list = rows.ToList();
        var grouped = (await GroupByDayAsync(list.Select(r => (r.DocumentId, r.At)), ActivityKind.FlashcardsReviewed, _ => string.Empty, ownerId, ct)).ToList();
        return grouped.Select(item =>
        {
            var day = item.At.ToOffset(TimeSpan.FromHours(-3)).Date;
            var remembered = list.Count(r => r.DocumentId == item.DocumentId && r.At.ToOffset(TimeSpan.FromHours(-3)).Date == day && r.Remembered);
            var total = item.Count ?? 0;
            var label = total == 1 ? "1 flashcard revisado" : $"{total} flashcards revisados";
            return item with { Description = $"{label}, lembrou de {remembered}" };
        });
    }

    /// <summary>Agrupa por documento e dia (horário de Brasília); o horário do grupo é o do item mais recente.</summary>
    private async Task<IEnumerable<ActivityItem>> GroupByDayAsync(
        IEnumerable<(Guid DocumentId, DateTimeOffset At)> rows,
        ActivityKind kind,
        Func<int, string> describe,
        Guid ownerId,
        CancellationToken ct)
    {
        var groups = rows.GroupBy(r => (r.DocumentId, Day: r.At.ToOffset(TimeSpan.FromHours(-3)).Date)).ToList();
        if (groups.Count == 0)
        {
            return [];
        }

        var ids = groups.Select(g => g.Key.DocumentId).Distinct().ToList();
        var map = await db.Documents.AsNoTracking().Where(d => d.OwnerId == ownerId && ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Title, ct);
        return groups.Select(g => new ActivityItem(kind, g.Max(x => x.At), describe(g.Count()), g.Key.DocumentId, map.GetValueOrDefault(g.Key.DocumentId), null, null, g.Count()));
    }
}
