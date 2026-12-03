using AnaliseDocumentos.Domain.Documents;
using FluentValidation;

namespace AnaliseDocumentos.Application.Documents;

public sealed record DocumentResponse(
    Guid Id,
    string Title,
    string OriginalFileName,
    long SizeBytes,
    string Status,
    string Stage,
    int? PageCount,
    int PagesProcessed,
    int ProgressPercent,
    int PagesWithoutText,
    string? FailureReason,
    Guid? FolderId,
    Guid? CategoryId,
    bool IsFavorite,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastOpenedAt,
    DateTimeOffset? ProcessedAt,
    int PagesFromOcr,
    string IndexStatus,
    string VisualStatus,
    string? VisualStatusReason);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record PageResponse(int Number, string Status, string? Text, int WordCount, string? Limitation, string TextSource, double? OcrConfidence);

public sealed record FolderResponse(Guid Id, string Name, Guid? ParentId, int DocumentCount, DateTimeOffset CreatedAt);

public sealed record TagResponse(Guid Id, string Name, int DocumentCount);

public sealed record ReadingProgressResponse(int CurrentPage, int? ListeningSentence, int MaxPageReached, DateTimeOffset? UpdatedAt);

public sealed record BookmarkResponse(Guid Id, int Page, string? Label, DateTimeOffset CreatedAt);

public enum DocumentSort
{
    Recent,
    Title,
    Created,
    Size,
    LastOpened,
}

/// <summary>Filtros da biblioteca. Todos opcionais.</summary>
public sealed class DocumentQuery
{
    public const int MaxPageSize = 100;

    /// <summary>Procura no título, no nome do arquivo e no texto das páginas.</summary>
    public string? Search { get; set; }

    public Guid? FolderId { get; set; }

    public Guid? CategoryId { get; set; }

    /// <summary>true = só documentos sem categoria.</summary>
    public bool? Uncategorized { get; set; }

    /// <summary>true = só documentos fora de pastas.</summary>
    public bool? Unfiled { get; set; }

    public string? Tag { get; set; }

    public bool? Favorite { get; set; }

    public DocumentStatus? Status { get; set; }

    public DocumentSort Sort { get; set; } = DocumentSort.Recent;

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 30;
}

public sealed record RenameRequest(string Title);

public sealed record MoveRequest(Guid? FolderId);

public sealed record CategoryAssignRequest(Guid? CategoryId);

public sealed record CategoryRequest(string Name, string Color);

public sealed record CategoryResponse(Guid Id, string Name, string Color, int DocumentCount, DateTimeOffset CreatedAt);

/// <summary>Por que a página apareceu na busca.</summary>
public enum SearchMatch
{
    /// <summary>Tem a frase exata (sem diferenciar acentos e maiúsculas).</summary>
    Exact,

    /// <summary>Tem as palavras, mas não a frase inteira junta.</summary>
    Words,

    /// <summary>Não tem as palavras, mas fala do mesmo assunto (busca por sentido).</summary>
    Meaning,
}

/// <summary>Uma página encontrada, com um trecho em volta, na ordem de relevância.</summary>
public sealed record SearchHit(Guid DocumentId, string Title, int Page, string Snippet, SearchMatch Match);

/// <summary>Resultado da busca. <c>MeaningAvailable</c> = false quando a busca por sentido estava fora do ar.</summary>
public sealed record SearchResponse(string Query, IReadOnlyList<SearchHit> Hits, bool Truncated, bool MeaningAvailable);

public sealed record FavoriteRequest(bool IsFavorite);

public sealed record TagsRequest(IReadOnlyList<string> Tags);

public sealed record FolderRequest(string Name, Guid? ParentId);

public sealed record ProgressRequest(int CurrentPage, int? ListeningSentence);

public sealed record BookmarkRequest(int Page, string? Label);

public sealed class DocumentQueryValidator : AbstractValidator<DocumentQuery>
{
    public DocumentQueryValidator()
    {
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Tag).MaximumLength(Domain.Documents.Tag.MaxNameLength);
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, DocumentQuery.MaxPageSize);
        RuleFor(q => q.Sort).IsInEnum();
    }
}

public sealed class RenameRequestValidator : AbstractValidator<RenameRequest>
{
    public RenameRequestValidator() =>
        RuleFor(r => r.Title).NotEmpty().WithMessage("Informe um título.").MaximumLength(Document.MaxTitleLength);
}

public sealed class TagsRequestValidator : AbstractValidator<TagsRequest>
{
    public TagsRequestValidator()
    {
        RuleFor(r => r.Tags).NotNull().Must(t => t.Count <= 20).WithMessage("Use no máximo 20 etiquetas.");
        RuleForEach(r => r.Tags).NotEmpty().WithMessage("Etiqueta vazia.").MaximumLength(Domain.Documents.Tag.MaxNameLength);
    }
}

public sealed class FolderRequestValidator : AbstractValidator<FolderRequest>
{
    public FolderRequestValidator() =>
        RuleFor(r => r.Name).NotEmpty().WithMessage("Informe o nome da pasta.").MaximumLength(Folder.MaxNameLength);
}

public sealed class ProgressRequestValidator : AbstractValidator<ProgressRequest>
{
    public ProgressRequestValidator()
    {
        RuleFor(r => r.CurrentPage).GreaterThanOrEqualTo(1);
        RuleFor(r => r.ListeningSentence).GreaterThanOrEqualTo(0).When(r => r.ListeningSentence is not null);
    }
}

public sealed class BookmarkRequestValidator : AbstractValidator<BookmarkRequest>
{
    public BookmarkRequestValidator()
    {
        RuleFor(r => r.Page).GreaterThanOrEqualTo(1);
        RuleFor(r => r.Label).MaximumLength(Bookmark.MaxLabelLength);
    }
}

public sealed class CategoryRequestValidator : AbstractValidator<CategoryRequest>
{
    public CategoryRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().WithMessage("Informe o nome da categoria.").MaximumLength(Category.MaxNameLength);
        RuleFor(r => r.Color).NotEmpty().Must(c => Category.Colors.Contains(c)).WithMessage("Cor inválida.");
    }
}

/// <summary>Linhas e palavras reconhecidas pelo OCR numa página, com posições relativas (0 a 1, a partir do topo).</summary>
public sealed record OcrLayoutResponse(int Page, IReadOnlyList<OcrLine> Lines);
