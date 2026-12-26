using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Documents;

public sealed record DocumentFile(StoredObject? File, string FileName, long TotalLength, bool RangeNotSatisfiable);

/// <summary>
/// Biblioteca do usuário. Toda consulta filtra pelo dono: documento de outra pessoa responde 404,
/// exatamente como um id que não existe (evita IDOR e não revela que o id existe).
/// </summary>
public sealed class LibraryService(
    IAppDbContext db,
    IObjectStorage storage,
    IMessagePublisher publisher,
    ICurrentUser currentUser,
    TimeProvider clock)
{
    public async Task<PagedResponse<DocumentResponse>> ListAsync(DocumentQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var ownerId = currentUser.RequiredId;
        var documents = db.Documents.AsNoTracking().Where(d => d.OwnerId == ownerId);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            documents = documents.Where(d =>
                d.Title.Contains(term)
                || d.OriginalFileName.Contains(term)
                || db.DocumentPages.Any(p => p.DocumentId == d.Id && p.Text != null && p.Text.Contains(term)));
        }

        if (query.FolderId is not null)
        {
            documents = documents.Where(d => d.FolderId == query.FolderId);
        }
        else if (query.Unfiled == true)
        {
            documents = documents.Where(d => d.FolderId == null);
        }

        if (query.CategoryId is not null)
        {
            documents = documents.Where(d => d.CategoryId == query.CategoryId);
        }
        else if (query.Uncategorized == true)
        {
            documents = documents.Where(d => d.CategoryId == null);
        }

        if (!string.IsNullOrWhiteSpace(query.Tag))
        {
            var normalized = query.Tag.Trim().ToUpperInvariant();
            documents = documents.Where(d => d.Tags.Any(dt =>
                db.Tags.Any(t => t.Id == dt.TagId && t.NormalizedName == normalized)));
        }

        if (query.Favorite is not null)
        {
            documents = documents.Where(d => d.IsFavorite == query.Favorite);
        }

        if (query.Status is not null)
        {
            documents = documents.Where(d => d.Status == query.Status);
        }

        documents = query.Sort switch
        {
            DocumentSort.Title => documents.OrderBy(d => d.Title).ThenBy(d => d.Id),
            DocumentSort.Created => documents.OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
            DocumentSort.Size => documents.OrderByDescending(d => d.SizeBytes).ThenBy(d => d.Id),
            DocumentSort.LastOpened => documents.OrderByDescending(d => d.LastOpenedAt).ThenByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
            _ => documents.OrderByDescending(d => d.UpdatedAt).ThenBy(d => d.Id),
        };

        var total = await documents.CountAsync(ct);
        var rows = await documents
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToRows(db)
            .ToListAsync(ct);

        return new PagedResponse<DocumentResponse>(rows.Select(r => r.ToResponse()).ToList(), query.Page, query.PageSize, total);
    }

    /// <summary>Abertos recentemente (para "Continuar lendo").</summary>
    public async Task<IReadOnlyList<DocumentResponse>> RecentAsync(int take, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var rows = await db.Documents.AsNoTracking()
            .Where(d => d.OwnerId == ownerId && d.LastOpenedAt != null)
            .OrderByDescending(d => d.LastOpenedAt)
            .Take(Math.Clamp(take, 1, 20))
            .ToRows(db)
            .ToListAsync(ct);
        return rows.Select(r => r.ToResponse()).ToList();
    }

    public Task<DocumentResponse> GetAsync(Guid id, CancellationToken ct) => db.LoadResponseAsync(currentUser.RequiredId, id, ct);

    public async Task<DocumentResponse> RenameAsync(Guid id, RenameRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var document = await FindOwnedAsync(id, ct);
        document.Rename(request.Title, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<DocumentResponse> SetCategoryAsync(Guid id, CategoryAssignRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await FindOwnedAsync(id, ct);
        if (request.CategoryId is not null && !await db.Categories.AnyAsync(c => c.Id == request.CategoryId && c.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.CategoryNotFound();
        }

        document.SetCategory(request.CategoryId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Busca o termo no texto das páginas (incluindo texto de OCR) e devolve onde ele aparece, com um trecho em volta.
    /// Busca literal, sem diferenciar maiúsculas e acentos conforme a collation do banco.
    /// </summary>
    public async Task<SearchResponse> SearchContentAsync(string query, Guid? documentId, CancellationToken ct)
    {
        const int MaxHits = 50;
        var ownerId = currentUser.RequiredId;
        var term = (query ?? string.Empty).Trim();
        if (term.Length < 2 || term.Length > 100)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["q"] = ["Digite de 2 a 100 caracteres."] });
        }

        var pages = db.DocumentPages.AsNoTracking()
            .Where(p => p.Text != null && p.Text.Contains(term))
            .Join(db.Documents.Where(d => d.OwnerId == ownerId && (documentId == null || d.Id == documentId)), p => p.DocumentId, d => d.Id, (p, d) => new { d.Id, d.Title, d.UpdatedAt, p.Number, p.Text });
        var rows = await pages.OrderByDescending(r => r.UpdatedAt).ThenBy(r => r.Id).ThenBy(r => r.Number).Take(MaxHits + 1).ToListAsync(ct);
        var hits = rows.Take(MaxHits).Select(r => new SearchHit(r.Id, r.Title, r.Number, Snippet(r.Text!, term))).ToList();
        return new SearchResponse(term, hits, rows.Count > MaxHits);
    }

    /// <summary>Trecho de ~240 caracteres em volta da primeira ocorrência (sem diferenciar maiúsculas nem acentos).</summary>
    internal static string Snippet(string text, string term)
    {
        var compare = System.Globalization.CultureInfo.GetCultureInfo("pt-BR").CompareInfo;
        var index = compare.IndexOf(text, term, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace);
        if (index < 0)
        {
            index = 0;
        }

        var start = Math.Max(0, index - 100);
        var end = Math.Min(text.Length, index + term.Length + 140);
        var snippet = string.Join(' ', text[start..end].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (start > 0 ? "… " : string.Empty) + snippet + (end < text.Length ? " …" : string.Empty);
    }

    public async Task<DocumentResponse> MoveAsync(Guid id, MoveRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await FindOwnedAsync(id, ct);
        if (request.FolderId is not null && !await db.Folders.AnyAsync(f => f.Id == request.FolderId && f.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.FolderNotFound();
        }

        document.MoveTo(request.FolderId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<DocumentResponse> SetFavoriteAsync(Guid id, FavoriteRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var document = await FindOwnedAsync(id, ct);
        document.SetFavorite(request.IsFavorite, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Define as etiquetas do documento. Etiquetas novas são criadas; as que ficam sem uso continuam na lista do usuário.</summary>
    public async Task<DocumentResponse> SetTagsAsync(Guid id, TagsRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.Include(d => d.Tags).SingleOrDefaultAsync(d => d.Id == id && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();

        var names = request.Tags.Select(t => t.Trim()).Where(t => t.Length > 0)
            .DistinctBy(t => t.ToUpperInvariant()).ToList();
        var normalized = names.Select(n => n.ToUpperInvariant()).ToList();
        var existing = await db.Tags.Where(t => t.OwnerId == ownerId && normalized.Contains(t.NormalizedName)).ToListAsync(ct);
        var created = names.Where(n => existing.TrueForAll(t => !string.Equals(t.NormalizedName, n, StringComparison.OrdinalIgnoreCase)))
            .Select(n => new Tag(ownerId, n)).ToList();
        db.Tags.AddRange(created);

        document.SetTags(existing.Concat(created), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Remove o documento e tudo ligado a ele. O arquivo é apagado pelo worker (via outbox), com novas tentativas se falhar.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var document = await FindOwnedAsync(id, ct);
        // Tira o documento das conversas (as conversas continuam, com os outros documentos).
        await db.Conversations.Where(c => c.OwnerId == document.OwnerId).SelectMany(c => c.Documents)
            .Where(cd => cd.DocumentId == id).ExecuteDeleteAsync(ct);
        // Comparações que usavam o documento perdem o sentido sem ele: são apagadas.
        await db.Comparisons.Where(c => c.OwnerId == document.OwnerId && c.Documents.Any(cd => cd.DocumentId == id)).ExecuteDeleteAsync(ct);
        db.Documents.Remove(document);
        await publisher.PublishAsync(new DeleteStoredFile(document.StorageKey), ct);
        await publisher.PublishAsync(new DeleteDocumentIndex(document.Id, document.OwnerId), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Coloca de novo na fila um documento que falhou. Páginas já processadas são mantidas.</summary>
    public async Task<DocumentResponse> ReprocessAsync(Guid id, CancellationToken ct)
    {
        var document = await FindOwnedAsync(id, ct);
        if (document.Status != DocumentStatus.Failed)
        {
            throw new ConflictException("Só é possível reprocessar documentos com falha.");
        }

        document.Enqueue(clock.GetUtcNow());
        await publisher.PublishAsync(new ProcessDocument(document.Id, document.OwnerId), ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<PageResponse>> GetPagesAsync(Guid id, int from, int to, CancellationToken ct)
    {
        await EnsureOwnedAsync(id, ct);
        from = Math.Max(1, from);
        to = Math.Clamp(to, from, from + 49);
        return await db.DocumentPages.AsNoTracking()
            .Where(p => p.DocumentId == id && p.Number >= from && p.Number <= to)
            .OrderBy(p => p.Number)
            .Select(p => new PageResponse(p.Number, p.Status.ToString(), p.Text, p.WordCount, p.Limitation, p.TextSource.ToString(), p.OcrConfidence))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Abre o PDF para o leitor. <paramref name="from"/>/<paramref name="to"/> vêm do cabeçalho Range
    /// (from nulo = últimos <paramref name="to"/> bytes). Sem range, devolve o arquivo inteiro.
    /// </summary>
    public async Task<DocumentFile> OpenFileAsync(Guid id, long? from, long? to, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var info = await db.Documents.AsNoTracking()
            .Where(d => d.Id == id && d.OwnerId == ownerId)
            .Select(d => new { d.StorageKey, d.OriginalFileName, d.SizeBytes })
            .SingleOrDefaultAsync(ct) ?? throw DocumentErrors.NotFound();

        ByteRange? range = null;
        if (from is not null || to is not null)
        {
            var size = info.SizeBytes;
            var start = from ?? Math.Max(0, size - (to ?? 0));
            var end = from is null ? size - 1 : Math.Min(to ?? size - 1, size - 1);
            if (start >= size || start > end)
            {
                return new DocumentFile(null, info.OriginalFileName, size, RangeNotSatisfiable: true);
            }

            range = new ByteRange(start, end);
        }

        var file = await storage.OpenReadAsync(info.StorageKey, range, ct)
            ?? throw new NotFoundException("O arquivo deste documento não foi encontrado.");
        return new DocumentFile(file, info.OriginalFileName, info.SizeBytes, RangeNotSatisfiable: false);
    }

    internal async Task EnsureOwnedAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        if (!await db.Documents.AnyAsync(d => d.Id == id && d.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.NotFound();
        }
    }

    private async Task<Document> FindOwnedAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Documents.SingleOrDefaultAsync(d => d.Id == id && d.OwnerId == ownerId, ct) ?? throw DocumentErrors.NotFound();
    }
}
