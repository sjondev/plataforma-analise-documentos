using System.Text.Json;
using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Domain.Auditing;
using AnaliseDocumentos.Infrastructure.Persistence;

namespace AnaliseDocumentos.Infrastructure.Auditing;

internal sealed class AuditLog(AppDbContext db, TimeProvider clock) : IAuditLog
{
    public async Task RecordAsync(
        string type,
        Guid? userId,
        string? targetType = null,
        string? targetId = null,
        IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken cancellationToken = default)
    {
        var json = details is { Count: > 0 } ? JsonSerializer.Serialize(details) : null;
        db.AuditEvents.Add(new AuditEvent(type, userId, clock.GetUtcNow(), targetType, targetId, json));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
