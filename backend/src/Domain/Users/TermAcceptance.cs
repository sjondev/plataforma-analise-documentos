using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Users;

/// <summary>
/// Aceite de um termo por um usuário, com a versão e a data. Um registro por aceite: quando o termo muda de versão,
/// o usuário aceita de novo e o histórico fica guardado.
/// </summary>
public sealed class TermAcceptance : Entity
{
    public const int MaxTermLength = 40;

    private TermAcceptance()
    {
    }

    public TermAcceptance(Guid userId, string term, int version, DateTimeOffset acceptedAt, string? userAgent)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("O usuário é obrigatório.", nameof(userId));
        }

        if (string.IsNullOrWhiteSpace(term) || term.Length > MaxTermLength)
        {
            throw new ArgumentException("Termo inválido.", nameof(term));
        }

        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "A versão do termo começa em 1.");
        }

        UserId = userId;
        Term = term;
        Version = version;
        AcceptedAt = acceptedAt;
        UserAgent = userAgent is { Length: > 512 } ? userAgent[..512] : userAgent;
    }

    public Guid UserId { get; private set; }

    public string Term { get; private set; } = string.Empty;

    public int Version { get; private set; }

    public DateTimeOffset AcceptedAt { get; private set; }

    public string? UserAgent { get; private set; }
}
