using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Common.Persistence;

/// <summary>Acesso aos dados usado pelos casos de uso. Implementado pelo AppDbContext na infraestrutura.</summary>
public interface IAppDbContext
{
    DbSet<Document> Documents { get; }

    DbSet<DocumentPage> DocumentPages { get; }

    DbSet<Folder> Folders { get; }

    DbSet<Tag> Tags { get; }

    DbSet<ReadingProgress> ReadingProgress { get; }

    DbSet<Bookmark> Bookmarks { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
