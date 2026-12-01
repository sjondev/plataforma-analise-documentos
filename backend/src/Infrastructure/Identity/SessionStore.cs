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
