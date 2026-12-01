using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Auditing;

/// <summary>Registro imutável de algo relevante para segurança ou LGPD (login, exclusão, acesso negado).</summary>
public sealed class AuditEvent : Entity
{
    private AuditEvent()
    {
    }

    public AuditEvent(string type, Guid? userId, DateTimeOffset occurredAt, string? targetType = null, string? targetId = null, string? details = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        Type = type;
        UserId = userId;
        OccurredAt = occurredAt;
        TargetType = targetType;
        TargetId = targetId;
        Details = details;
    }

    public string Type { get; private set; } = string.Empty;

    public Guid? UserId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string? TargetType { get; private set; }

    public string? TargetId { get; private set; }

    /// <summary>JSON curto com contexto. Nunca guarda senha, token ou conteúdo de documento.</summary>
    public string? Details { get; private set; }
}
