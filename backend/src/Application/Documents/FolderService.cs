using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Documents;

/// <summary>Pastas e etiquetas do usuário.</summary>
public sealed class FolderService(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    public async Task<IReadOnlyList<FolderResponse>> ListAsync(CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Folders.AsNoTracking()
            .Where(f => f.OwnerId == ownerId)
            .OrderBy(f => f.Name)
            .Select(f => new FolderResponse(f.Id, f.Name, f.ParentId, db.Documents.Count(d => d.FolderId == f.Id), f.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<FolderResponse> CreateAsync(FolderRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        await EnsureParentAsync(request.ParentId, null, ownerId, ct);
        await EnsureUniqueAsync(request.Name, request.ParentId, null, ownerId, ct);

        var folder = new Folder(ownerId, request.Name, request.ParentId, clock.GetUtcNow());
        db.Folders.Add(folder);
        await db.SaveChangesAsync(ct);
        return new FolderResponse(folder.Id, folder.Name, folder.ParentId, 0, folder.CreatedAt);
    }

    public async Task<FolderResponse> RenameAsync(Guid id, FolderRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var folder = await db.Folders.SingleOrDefaultAsync(f => f.Id == id && f.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.FolderNotFound();
        await EnsureUniqueAsync(request.Name, folder.ParentId, id, ownerId, ct);
        folder.Rename(request.Name);
        await db.SaveChangesAsync(ct);
        var count = await db.Documents.CountAsync(d => d.FolderId == id, ct);
        return new FolderResponse(folder.Id, folder.Name, folder.ParentId, count, folder.CreatedAt);
    }

    /// <summary>Apaga a pasta. Os documentos dela (e de subpastas) voltam para "Sem pasta"; nenhum documento é apagado.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var folder = await db.Folders.SingleOrDefaultAsync(f => f.Id == id && f.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.FolderNotFound();
        var children = await db.Folders.Where(f => f.ParentId == id && f.OwnerId == ownerId).ToListAsync(ct);
        var folderIds = children.Select(c => c.Id).Append(id).ToList();

        var now = clock.GetUtcNow();
        var documents = await db.Documents.Where(d => d.OwnerId == ownerId && d.FolderId != null && folderIds.Contains(d.FolderId.Value))
            .ToListAsync(ct);
        foreach (var document in documents)
        {
            document.MoveTo(null, now);
        }

        db.Folders.RemoveRange(children);
        await db.SaveChangesAsync(ct);
        db.Folders.Remove(folder);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<TagResponse>> ListTagsAsync(CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Tags.AsNoTracking()
            .Where(t => t.OwnerId == ownerId)
            .OrderBy(t => t.Name)
            .Select(t => new TagResponse(t.Id, t.Name, db.Documents.Count(d => d.Tags.Any(dt => dt.TagId == t.Id))))
            .ToListAsync(ct);
    }

    private async Task EnsureParentAsync(Guid? parentId, Guid? selfId, Guid ownerId, CancellationToken ct)
    {
        if (parentId is null)
        {
            return;
        }

        var parent = await db.Folders.AsNoTracking().SingleOrDefaultAsync(f => f.Id == parentId && f.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.FolderNotFound();
        if (parent.ParentId is not null || parent.Id == selfId)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["parentId"] = ["Só é possível criar um nível de subpasta."],
            });
        }
    }

    private async Task EnsureUniqueAsync(string name, Guid? parentId, Guid? selfId, Guid ownerId, CancellationToken ct)
    {
        var trimmed = name.Trim();
        if (await db.Folders.AnyAsync(f => f.OwnerId == ownerId && f.ParentId == parentId && f.Name == trimmed && f.Id != selfId, ct))
        {
            throw new ConflictException("Já existe uma pasta com esse nome aqui.");
        }
    }
}
