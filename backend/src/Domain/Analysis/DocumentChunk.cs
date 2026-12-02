using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Analysis;

public enum ChunkKind
{
    /// <summary>Trecho do texto corrido.</summary>
    Text,

    /// <summary>Explicação de um gráfico, tabela ou diagrama.</summary>
    Element,
}

/// <summary>
/// Trecho do documento com contexto (página, capítulo, seção). É a unidade recuperada pelo chat (RAG)
/// e indexada no banco vetorial com o mesmo Id.
/// </summary>
public sealed class DocumentChunk : Entity, IOwnedResource
{
    public const int MaxSectionLength = 400;

    private DocumentChunk()
    {
    }

    public DocumentChunk(Guid documentId, Guid ownerId, int ordinal, int pageStart, int pageEnd, string? section, string text, ChunkKind kind, Guid? elementId = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageStart);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageEnd, pageStart);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        DocumentId = documentId;
        OwnerId = ownerId;
        Ordinal = ordinal;
        PageStart = pageStart;
        PageEnd = pageEnd;
        Section = string.IsNullOrWhiteSpace(section) ? null : (section.Length <= MaxSectionLength ? section : section[..MaxSectionLength]);
        Text = text;
        Kind = kind;
        ElementId = elementId;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public int Ordinal { get; private set; }

    public int PageStart { get; private set; }

    public int PageEnd { get; private set; }

    /// <summary>Caminho de títulos: "Capítulo 2 › 2.1 Receita".</summary>
    public string? Section { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public ChunkKind Kind { get; private set; }

    public Guid? ElementId { get; private set; }
}
