using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Analysis;

/// <summary>Tipo de elemento visual encontrado numa página.</summary>
public enum ElementKind
{
    Chart,
    Table,
    Diagram,
    Flowchart,
    Image,
    Formula,
    Annotation,
    Other,
}

/// <summary>
/// Gráfico, tabela, diagrama etc. interpretado pela IA. Os dados estruturados ficam em <see cref="DataJson"/>
/// (validados contra o esquema da versão de prompt usada); a explicação em português fica em <see cref="Explanation"/>.
/// </summary>
public sealed class PageElement : Entity, IOwnedResource
{
    private PageElement()
    {
    }

    public PageElement(
        Guid documentId,
        Guid ownerId,
        int pageNumber,
        int ordinal,
        ElementKind kind,
        string? title,
        string explanation,
        string dataJson,
        bool hasApproximateValues,
        bool continuesFromPreviousPage,
        string model,
        string promptVersion,
        DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);
        DocumentId = documentId;
        OwnerId = ownerId;
        PageNumber = pageNumber;
        Ordinal = ordinal;
        Kind = kind;
        Title = title is null ? null : Clip(title.Trim(), 300);
        Explanation = explanation.Trim();
        DataJson = dataJson;
        HasApproximateValues = hasApproximateValues;
        ContinuesFromPreviousPage = continuesFromPreviousPage;
        Model = model;
        PromptVersion = promptVersion;
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public int PageNumber { get; private set; }

    /// <summary>Ordem do elemento na página.</summary>
    public int Ordinal { get; private set; }

    public ElementKind Kind { get; private set; }

    public string? Title { get; private set; }

    public string Explanation { get; private set; } = string.Empty;

    public string DataJson { get; private set; } = "{}";

    /// <summary>Valores lidos "a olho" no gráfico: a interface avisa que são aproximados.</summary>
    public bool HasApproximateValues { get; private set; }

    /// <summary>Tabela que começou na página anterior.</summary>
    public bool ContinuesFromPreviousPage { get; private set; }

    public string Model { get; private set; } = string.Empty;

    public string PromptVersion { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
