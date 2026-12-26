using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Users;

/// <summary>
/// Sessão de login de um usuário em um aparelho. Permite listar aparelhos conectados
/// e encerrar uma sessão específica (por exemplo, um celular perdido).
/// </summary>
public sealed class UserSession : Entity
{
    private UserSession()
    {
    }

    public UserSession(Guid userId, DateTimeOffset createdAt, TimeSpan lifetime, string? userAgent)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("O usuário da sessão é obrigatório.", nameof(userId));
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "A duração da sessão precisa ser positiva.");
        }

        UserId = userId;
        CreatedAt = createdAt;
        LastSeenAt = createdAt;
        ExpiresAt = createdAt.Add(lifetime);
        UserAgent = userAgent is { Length: > 512 } ? userAgent[..512] : userAgent;
    }

    public Guid UserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? UserAgent { get; private set; }

    /// <summary>Token de concorrência otimista (rowversion no SQL Server).</summary>
    public byte[] Version { get; private set; } = [];

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    public void Touch(DateTimeOffset now)
    {
        if (IsActive(now) && now > LastSeenAt)
        {
            LastSeenAt = now;
        }
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;

    /// <summary>Hash (SHA-256) do refresh token atual do aplicativo. Nulo nas sessões do app web (cookie).</summary>
    public string? RefreshTokenHash { get; private set; }

    /// <summary>Hash do refresh token anterior. Se ele for usado de novo, o token vazou e a sessão é encerrada.</summary>
    public string? PreviousRefreshTokenHash { get; private set; }

    /// <summary>Guarda o hash do novo refresh token e estende a sessão (renovação deslizante).</summary>
    public void RotateRefreshToken(string newHash, DateTimeOffset now, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newHash);
        if (!IsActive(now))
        {
            throw new InvalidOperationException("A sessão não está ativa.");
        }

        PreviousRefreshTokenHash = RefreshTokenHash;
        RefreshTokenHash = newHash;
        LastSeenAt = now;
        ExpiresAt = now.Add(lifetime);
    }
}
