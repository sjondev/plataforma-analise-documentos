using System.Security.Cryptography;
using System.Text;
using AnaliseDocumentos.Domain.Users;
using AnaliseDocumentos.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Infrastructure.Identity;

/// <summary>Sessões de login persistidas, para poder encerrá-las no servidor (o cookie sozinho não basta).</summary>
public sealed class SessionStore(AppDbContext db, TimeProvider clock)
{
    public static readonly TimeSpan ShortLifetime = TimeSpan.FromHours(12);
    public static readonly TimeSpan LongLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(5);

    public async Task<UserSession> CreateAsync(Guid userId, bool rememberMe, string? userAgent, CancellationToken cancellationToken)
    {
        var session = new UserSession(userId, clock.GetUtcNow(), rememberMe ? LongLifetime : ShortLifetime, userAgent);
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return session;
    }

    /// <summary>Confere se a sessão existe, é do usuário e está ativa. Atualiza o "visto por último" no máximo a cada 5 minutos.</summary>
    public async Task<bool> ValidateAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var session = await db.UserSessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (session is null || !session.IsActive(now))
        {
            return false;
        }

        if (now - session.LastSeenAt >= TouchInterval)
        {
            session.Touch(now);
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Outra requisição atualizou a sessão ao mesmo tempo (ou ela foi encerrada). Confere de novo.
                await db.Entry(session).ReloadAsync(cancellationToken).ConfigureAwait(false);
                return session.IsActive(now);
            }
        }

        return true;
    }

    public async Task RevokeAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        var session = await db.UserSessions.SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return;
        }

        session.Revoke(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Cria a sessão do aplicativo e devolve o refresh token (só o hash fica no banco).
    /// Formato do token: "{id da sessão}.{segredo aleatório}".
    /// </summary>
    public async Task<(UserSession Session, string RefreshToken)> CreateForAppAsync(Guid userId, string? userAgent, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var session = new UserSession(userId, now, LongLifetime, userAgent);
        var token = NewRefreshToken(session.Id);
        session.RotateRefreshToken(Hash(token), now, LongLifetime);
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (session, token);
    }

    /// <summary>
    /// Troca o refresh token por um novo (cada token vale uma vez). Devolve nulo se o token não vale.
    /// Se um token já trocado aparecer de novo, alguém copiou o token: a sessão inteira é encerrada.
    /// </summary>
    public async Task<RefreshResult?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (!TryParseSessionId(refreshToken, out var sessionId))
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var session = await db.UserSessions.SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || !session.IsActive(now) || session.RefreshTokenHash is null)
        {
            return null;
        }

        var hash = Hash(refreshToken);
        if (!FixedEquals(hash, session.RefreshTokenHash))
        {
            if (session.PreviousRefreshTokenHash is not null && FixedEquals(hash, session.PreviousRefreshTokenHash))
            {
                session.Revoke(now);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return new RefreshResult(session, null, ReuseDetected: true);
            }

            return null;
        }

        var token = NewRefreshToken(session.Id);
        session.RotateRefreshToken(Hash(token), now, LongLifetime);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Duas renovações ao mesmo tempo com o mesmo token: só a primeira vale.
            return null;
        }

        return new RefreshResult(session, token, ReuseDetected: false);
    }

    /// <summary>Encerra a sessão dona do refresh token (sair no aplicativo sem access token válido).</summary>
    public async Task<Guid?> RevokeByRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (!TryParseSessionId(refreshToken, out var sessionId))
        {
            return null;
        }

        var session = await db.UserSessions.SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken).ConfigureAwait(false);
        if (session?.RefreshTokenHash is null || !FixedEquals(Hash(refreshToken), session.RefreshTokenHash))
        {
            return null;
        }

        session.Revoke(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return session.UserId;
    }

    private static string NewRefreshToken(Guid sessionId) =>
        sessionId.ToString("N") + "." + Base64Url(RandomNumberGenerator.GetBytes(32));

    private static bool TryParseSessionId(string? token, out Guid sessionId)
    {
        sessionId = Guid.Empty;
        return token is { Length: < 200 } && token.IndexOf('.', StringComparison.Ordinal) is 32
            && Guid.TryParseExact(token[..32], "N", out sessionId);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Encerra todas as sessões do usuário (troca de senha, suspeita de invasão).</summary>
    public async Task<int> RevokeAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var active = await db.UserSessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var session in active)
        {
            session.Revoke(now);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return active.Count;
    }
}

/// <summary>Resultado da renovação. <see cref="RefreshToken"/> é nulo quando houve reuso (sessão encerrada).</summary>
public sealed record RefreshResult(UserSession Session, string? RefreshToken, bool ReuseDetected);
