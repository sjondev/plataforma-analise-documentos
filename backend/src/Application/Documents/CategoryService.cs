using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Documents;

/// <summary>Categorias do usuário (uma por documento), usadas como filtro da biblioteca.</summary>
public sealed class CategoryService(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    public const int MaxCategories = 50;

    public async Task<IReadOnlyList<CategoryResponse>> ListAsync(CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Categories.AsNoTracking().Where(c => c.OwnerId == ownerId).OrderBy(c => c.Name)
            .Select(c => new CategoryResponse(c.Id, c.Name, c.Color, db.Documents.Count(d => d.CategoryId == c.Id), c.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<CategoryResponse> CreateAsync(CategoryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        if (await db.Categories.CountAsync(c => c.OwnerId == ownerId, ct) >= MaxCategories)
        {
            throw new ConflictException($"Você pode ter no máximo {MaxCategories} categorias.");
        }

        var category = new Category(ownerId, request.Name, request.Color, clock.GetUtcNow());
        await EnsureUniqueAsync(ownerId, category.NormalizedName, null, ct);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        return new CategoryResponse(category.Id, category.Name, category.Color, 0, category.CreatedAt);
    }

    public async Task<CategoryResponse> UpdateAsync(Guid id, CategoryRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.CategoryNotFound();
        category.Update(request.Name, request.Color);
        await EnsureUniqueAsync(ownerId, category.NormalizedName, id, ct);
        await db.SaveChangesAsync(ct);
        var count = await db.Documents.CountAsync(d => d.CategoryId == id, ct);
        return new CategoryResponse(category.Id, category.Name, category.Color, count, category.CreatedAt);
    }

    /// <summary>Apaga a categoria. Os documentos continuam na biblioteca, só ficam sem categoria.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.CategoryNotFound();
        var now = clock.GetUtcNow();
        foreach (var document in await db.Documents.Where(d => d.OwnerId == ownerId && d.CategoryId == id).ToListAsync(ct))
        {
            document.SetCategory(null, now);
        }

        await db.SaveChangesAsync(ct);
        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureUniqueAsync(Guid ownerId, string normalizedName, Guid? exceptId, CancellationToken ct)
    {
        if (await db.Categories.AnyAsync(c => c.OwnerId == ownerId && c.NormalizedName == normalizedName && c.Id != exceptId, ct))
        {
            throw new ConflictException("Já existe uma categoria com esse nome.");
        }
    }
}
