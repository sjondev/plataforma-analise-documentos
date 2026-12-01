using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Documents;

/// <summary>Onde a pessoa parou em um documento (página e, ao ouvir, a frase).</summary>
public sealed class ReadingProgress : IOwnedResource
{
    private ReadingProgress()
    {
    }

    public ReadingProgress(Guid documentId, Guid ownerId)
    {
        DocumentId = documentId;
        OwnerId = ownerId;
        CurrentPage = 1;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public int CurrentPage { get; private set; }

    /// <summary>Índice da frase na página, para o "Ouvir" continuar de onde parou.</summary>
    public int? ListeningSentence { get; private set; }

    public int MaxPageReached { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public void Update(int page, int? sentence, int pageCount, DateTimeOffset now)
    {
        CurrentPage = Math.Clamp(page, 1, Math.Max(1, pageCount));
        ListeningSentence = sentence is >= 0 ? sentence : null;
        MaxPageReached = Math.Max(MaxPageReached, CurrentPage);
        UpdatedAt = now;
    }
}

/// <summary>Marcador numa página, com nome opcional.</summary>
public sealed class Bookmark : Entity, IOwnedResource
{
    public const int MaxLabelLength = 120;

    private Bookmark()
    {
    }

    public Bookmark(Guid documentId, Guid ownerId, int page, string? label, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        DocumentId = documentId;
        OwnerId = ownerId;
        Page = page;
        Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim()[..Math.Min(label.Trim().Length, MaxLabelLength)];
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public int Page { get; private set; }

    public string? Label { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
