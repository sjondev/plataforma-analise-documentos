using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Documents;

/// <summary>Progresso de leitura/escuta e marcadores.</summary>
public sealed class ReadingService(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    public async Task<ReadingProgressResponse> GetProgressAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureOwnedAsync(documentId, ownerId, ct);
        var progress = await db.ReadingProgress.AsNoTracking().SingleOrDefaultAsync(p => p.DocumentId == documentId, ct);
        return progress is null
            ? new ReadingProgressResponse(1, null, 0, null)
            : new ReadingProgressResponse(progress.CurrentPage, progress.ListeningSentence, progress.MaxPageReached, progress.UpdatedAt);
    }

    /// <summary>Salva onde a pessoa parou e marca o documento como aberto agora (alimenta "Continuar lendo").</summary>
    public async Task<ReadingProgressResponse> SaveProgressAsync(Guid documentId, ProgressRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();

        var now = clock.GetUtcNow();
        var progress = await db.ReadingProgress.SingleOrDefaultAsync(p => p.DocumentId == documentId, ct);
        if (progress is null)
        {
            progress = new ReadingProgress(documentId, ownerId);
            db.ReadingProgress.Add(progress);
        }

        progress.Update(request.CurrentPage, request.ListeningSentence, document.PageCount ?? request.CurrentPage, now);
        document.MarkOpened(now);
        await db.SaveChangesAsync(ct);
        return new ReadingProgressResponse(progress.CurrentPage, progress.ListeningSentence, progress.MaxPageReached, progress.UpdatedAt);
    }

    public async Task<IReadOnlyList<BookmarkResponse>> ListBookmarksAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureOwnedAsync(documentId, ownerId, ct);
        return await db.Bookmarks.AsNoTracking()
            .Where(b => b.DocumentId == documentId && b.OwnerId == ownerId)
            .OrderBy(b => b.Page).ThenBy(b => b.CreatedAt)
            .Select(b => new BookmarkResponse(b.Id, b.Page, b.Label, b.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<BookmarkResponse> AddBookmarkAsync(Guid documentId, BookmarkRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var pageCount = await db.Documents.Where(d => d.Id == documentId && d.OwnerId == ownerId)
            .Select(d => new { d.PageCount }).SingleOrDefaultAsync(ct) ?? throw DocumentErrors.NotFound();
        if (pageCount.PageCount is not null && request.Page > pageCount.PageCount)
        {
            throw new Common.Errors.ValidationFailedException(new Dictionary<string, string[]>
            {
                ["page"] = [$"O documento tem {pageCount.PageCount} páginas."],
            });
        }

        var bookmark = new Bookmark(documentId, ownerId, request.Page, request.Label, clock.GetUtcNow());
        db.Bookmarks.Add(bookmark);
        await db.SaveChangesAsync(ct);
        return new BookmarkResponse(bookmark.Id, bookmark.Page, bookmark.Label, bookmark.CreatedAt);
    }

    public async Task DeleteBookmarkAsync(Guid documentId, Guid bookmarkId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var bookmark = await db.Bookmarks.SingleOrDefaultAsync(b => b.Id == bookmarkId && b.DocumentId == documentId && b.OwnerId == ownerId, ct)
            ?? throw new Common.Errors.NotFoundException("Marcador não encontrado.");
        db.Bookmarks.Remove(bookmark);
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureOwnedAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.NotFound();
        }
    }
}
