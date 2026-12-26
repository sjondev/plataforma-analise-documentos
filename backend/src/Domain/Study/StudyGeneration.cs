using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Study;

public enum StudyGenerationKind
{
    Flashcards,
    Quiz,
}

/// <summary>Pedido de geração de flashcards ou de um questionário pela IA (processado pelo worker de IA).</summary>
public sealed class StudyGeneration : Entity, IOwnedResource
{
    public const int MaxTopicLength = 300;
    public const int MinCount = 3;
    public const int MaxCount = 40;

    private StudyGeneration()
    {
    }

    public StudyGeneration(Guid documentId, Guid ownerId, StudyGenerationKind kind, int count, string? topic, DateTimeOffset now)
    {
        if (count is < MinCount or > MaxCount)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"Peça entre {MinCount} e {MaxCount} itens.");
        }

        DocumentId = documentId;
        OwnerId = ownerId;
        Kind = kind;
        Count = count;
        Topic = string.IsNullOrWhiteSpace(topic) ? null : topic.Trim()[..Math.Min(topic.Trim().Length, MaxTopicLength)];
        Status = AnalysisStatus.Queued;
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public StudyGenerationKind Kind { get; private set; }

    public int Count { get; private set; }

    /// <summary>Assunto escolhido (opcional). Sem assunto, cobre o documento inteiro.</summary>
    public string? Topic { get; private set; }

    public AnalysisStatus Status { get; private set; }

    public string? FailureReason { get; private set; }

    public string? Model { get; private set; }

    public string? PromptVersion { get; private set; }

    /// <summary>Quantos itens foram criados (pode ser menos que o pedido se o documento for curto).</summary>
    public int Created { get; private set; }

    /// <summary>Questionário criado (quando <see cref="Kind"/> é Quiz).</summary>
    public Guid? QuizId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public void Start() => Status = AnalysisStatus.Running;

    public void Complete(int created, Guid? quizId, string model, string promptVersion, DateTimeOffset now)
    {
        Status = AnalysisStatus.Done;
        Created = created;
        QuizId = quizId;
        Model = model;
        PromptVersion = promptVersion;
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
