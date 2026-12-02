using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Study;

/// <summary>Comparação de 2 a 5 documentos: diferenças, pontos em comum e contradições, com referência a cada um.</summary>
public sealed class Comparison : Entity, IOwnedResource
{
    public const int MinDocuments = 2;
    public const int MaxDocuments = 5;
    public const int MaxInstructionLength = 2000;

    private readonly List<ComparisonDocument> _documents = [];

    private Comparison()
    {
    }

    public Comparison(Guid ownerId, IReadOnlyList<Guid> documentIds, string? instruction, DateTimeOffset now)
    {
        var distinct = documentIds.Distinct().ToList();
        if (distinct.Count is < MinDocuments or > MaxDocuments)
        {
            throw new ArgumentException($"Escolha de {MinDocuments} a {MaxDocuments} documentos diferentes.", nameof(documentIds));
        }

        OwnerId = ownerId;
        Instruction = string.IsNullOrWhiteSpace(instruction) ? null : instruction.Trim();
        Status = AnalysisStatus.Queued;
        CreatedAt = now;
        for (var i = 0; i < distinct.Count; i++)
        {
            _documents.Add(new ComparisonDocument(Id, distinct[i], i + 1));
        }
    }

    public Guid OwnerId { get; private set; }

    /// <summary>Foco opcional da comparação (ex.: "prazos e multas").</summary>
    public string? Instruction { get; private set; }

    public AnalysisStatus Status { get; private set; }

    /// <summary>Markdown com referências no formato [D1 p. 3] (documento 1, página 3).</summary>
    public string? Result { get; private set; }

    public string? FailureReason { get; private set; }

    public string? Model { get; private set; }

    public string? PromptVersion { get; private set; }

    public bool FromCache { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public IReadOnlyList<ComparisonDocument> Documents => _documents;

    public void Start() => Status = AnalysisStatus.Running;

    public void Complete(string result, string model, string promptVersion, bool fromCache, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(result);
        Result = result;
        Model = model;
        PromptVersion = promptVersion;
        FromCache = fromCache;
        Status = AnalysisStatus.Done;
        FailureReason = null;
        CompletedAt = now;
    }

    public void Fail(string reason, DateTimeOffset now)
    {
        Status = AnalysisStatus.Failed;
        FailureReason = reason.Length <= 500 ? reason : reason[..500];
        CompletedAt = now;
    }
}

/// <summary>Documento numa comparação. <see cref="Ordinal"/> é o N de "D N" nas referências.</summary>
public sealed class ComparisonDocument
{
    private ComparisonDocument()
    {
    }

    internal ComparisonDocument(Guid comparisonId, Guid documentId, int ordinal)
    {
        ComparisonId = comparisonId;
        DocumentId = documentId;
        Ordinal = ordinal;
    }

    public Guid ComparisonId { get; private set; }

    public Guid DocumentId { get; private set; }

    public int Ordinal { get; private set; }
}
