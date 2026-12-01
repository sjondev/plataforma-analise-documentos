using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Documents;

/// <summary>Pasta da biblioteca. Um nível de subpasta por enquanto (ParentId opcional).</summary>
public sealed class Folder : Entity, IOwnedResource
{
    public const int MaxNameLength = 100;

    private Folder()
    {
    }

    public Folder(Guid ownerId, string name, Guid? parentId, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("O dono da pasta é obrigatório.", nameof(ownerId));
        }

        OwnerId = ownerId;
        ParentId = parentId;
        CreatedAt = now;
        Rename(name);
    }

    public Guid OwnerId { get; private set; }

    public Guid? ParentId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        Name = trimmed.Length <= MaxNameLength ? trimmed : trimmed[..MaxNameLength];
    }
}

/// <summary>Etiqueta livre do usuário (ex.: "trabalho", "faculdade").</summary>
public sealed class Tag : Entity, IOwnedResource
{
    public const int MaxNameLength = 40;

    private Tag()
    {
    }

    public Tag(Guid ownerId, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        OwnerId = ownerId;
        var trimmed = name.Trim();
        Name = trimmed.Length <= MaxNameLength ? trimmed : trimmed[..MaxNameLength];
        NormalizedName = Name.ToUpperInvariant();
    }

    public Guid OwnerId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string NormalizedName { get; private set; } = string.Empty;
}

public sealed class DocumentTag
{
    private DocumentTag()
    {
    }

    internal DocumentTag(Guid documentId, Guid tagId)
    {
        DocumentId = documentId;
        TagId = tagId;
    }

    public Guid DocumentId { get; private set; }

    public Guid TagId { get; private set; }
}
