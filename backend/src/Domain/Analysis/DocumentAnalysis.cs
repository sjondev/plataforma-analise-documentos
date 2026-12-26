using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Analysis;

public enum AnalysisMode
{
    Quick,
    Detailed,
    Executive,
    Technical,
    Critical,
    Custom,

    /// <summary>Modo de estudo: explicações didáticas, exemplos, glossário e revisão por assunto.</summary>
    Study,
}

public enum AnalysisStatus
{
    Queued,
    Running,
    Done,
    Failed,
}

/// <summary>Um pedido de análise (resumo rápido, detalhado, executivo, técnico, crítico ou personalizado) e o resultado.</summary>
public sealed class DocumentAnalysis : Entity, IOwnedResource
{
    public const int MaxInstructionLength = 2000;

    private DocumentAnalysis()
    {
    }

    public DocumentAnalysis(Guid documentId, Guid ownerId, AnalysisMode mode, string? instruction, DateTimeOffset now)
    {
        if (mode == AnalysisMode.Custom && string.IsNullOrWhiteSpace(instruction))
        {
            throw new ArgumentException("A análise personalizada precisa dizer o que você quer entender.", nameof(instruction));
        }

        DocumentId = documentId;
        OwnerId = ownerId;
        Mode = mode;
        Instruction = mode switch
        {
            AnalysisMode.Custom => instruction!.Trim(),
            AnalysisMode.Study when !string.IsNullOrWhiteSpace(instruction) => instruction.Trim(),
            _ => null,
        };
        Status = AnalysisStatus.Queued;
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public AnalysisMode Mode { get; private set; }

    /// <summary>O que a pessoa quer entender (só na análise personalizada).</summary>
    public string? Instruction { get; private set; }

    public AnalysisStatus Status { get; private set; }

    /// <summary>Resultado em Markdown, com referências de página no formato [p. 12].</summary>
    public string? Result { get; private set; }

    public string? FailureReason { get; private set; }

    public string? Model { get; private set; }

    public string? PromptVersion { get; private set; }

    /// <summary>Reaproveitado do cache (mesmo arquivo, modo e versão de prompt): não gerou custo.</summary>
    public bool FromCache { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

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

/// <summary>
/// Resumo intermediário de uma parte do documento (resumo hierárquico). Guardado para não repetir chamadas
/// quando outro modo de análise do mesmo documento precisar dele.
/// </summary>
public sealed class SectionSummary : Entity
{
    private SectionSummary()
    {
    }

    public SectionSummary(Guid documentId, int level, int ordinal, int pageStart, int pageEnd, string? title, string text, string model, string promptVersion, DateTimeOffset now)
    {
        DocumentId = documentId;
        Level = level;
        Ordinal = ordinal;
        PageStart = pageStart;
        PageEnd = pageEnd;
        Title = title;
        Text = text;
        Model = model;
        PromptVersion = promptVersion;
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    /// <summary>1 = bloco de páginas, 2 = grupo de blocos, e assim por diante.</summary>
    public int Level { get; private set; }

    public int Ordinal { get; private set; }

    public int PageStart { get; private set; }

    public int PageEnd { get; private set; }

    public string? Title { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    public string PromptVersion { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }
}
