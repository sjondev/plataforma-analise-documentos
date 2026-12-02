using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Analysis;

/// <summary>Uma chamada a um modelo de IA: quem, para quê, quantos tokens e quanto custou. Base das cotas.</summary>
public sealed class AiUsage : Entity
{
    private AiUsage()
    {
    }

    public AiUsage(Guid userId, string operation, string provider, string model, long inputTokens, long outputTokens, decimal costUsd, Guid? documentId, DateTimeOffset now)
    {
        UserId = userId;
        Operation = operation;
        Provider = provider;
        Model = model;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CostUsd = costUsd;
        DocumentId = documentId;
        CreatedAt = now;
    }

    public Guid UserId { get; private set; }

    /// <summary>chat, visual, summary, analysis, embedding.</summary>
    public string Operation { get; private set; } = string.Empty;

    public string Provider { get; private set; } = string.Empty;

    public string Model { get; private set; } = string.Empty;

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    public decimal CostUsd { get; private set; }

    public Guid? DocumentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
