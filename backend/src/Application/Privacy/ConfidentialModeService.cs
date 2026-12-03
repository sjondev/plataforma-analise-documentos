using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Privacy;

/// <summary>
/// Termo do modo sigiloso. O documento aberto nesse modo nunca chega ao servidor; aqui fica só o aceite do termo
/// (versão, data e navegador ou aparelho). Quando o texto muda, a versão sobe e o app pede o aceite de novo.
/// </summary>
public sealed class ConfidentialModeService(IAppDbContext db, ICurrentUser currentUser, IAuditLog audit, TimeProvider clock)
{
    public async Task<ConfidentialTermResponse> GetAsync(CancellationToken ct)
    {
        var userId = currentUser.RequiredId;
        var last = await db.TermAcceptances.AsNoTracking()
            .Where(t => t.UserId == userId && t.Term == ConfidentialModeTerm.Key)
            .OrderByDescending(t => t.Version).ThenByDescending(t => t.AcceptedAt)
            .FirstOrDefaultAsync(ct);
        return Response(last);
    }

    public async Task<ConfidentialTermResponse> AcceptAsync(AcceptTermRequest request, string? userAgent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Version != ConfidentialModeTerm.Version)
        {
            throw new ConflictException("O termo do modo sigiloso mudou. Leia a versão atual antes de aceitar.");
        }

        var userId = currentUser.RequiredId;
        var acceptance = new TermAcceptance(userId, ConfidentialModeTerm.Key, ConfidentialModeTerm.Version, clock.GetUtcNow(), userAgent);
        db.TermAcceptances.Add(acceptance);
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(
            AuditEventTypes.TermAccepted,
            userId,
            targetType: "term",
            targetId: ConfidentialModeTerm.Key,
            details: new Dictionary<string, string?> { ["version"] = ConfidentialModeTerm.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            cancellationToken: ct);
        return Response(acceptance);
    }

    private static ConfidentialTermResponse Response(TermAcceptance? last) => new(
        ConfidentialModeTerm.Key,
        ConfidentialModeTerm.Version,
        ConfidentialModeTerm.Title,
        ConfidentialModeTerm.Text,
        last?.Version,
        last?.AcceptedAt,
        last?.Version != ConfidentialModeTerm.Version);
}

/// <summary>Termo do modo sigiloso e o aceite mais recente do usuário.</summary>
/// <param name="Term">Identificador do termo.</param>
/// <param name="Version">Versão atual do termo.</param>
/// <param name="Title">Título para mostrar.</param>
/// <param name="Text">Texto do termo, em Markdown simples (parágrafos e listas).</param>
/// <param name="AcceptedVersion">Última versão aceita pelo usuário; vazio se nunca aceitou.</param>
/// <param name="AcceptedAt">Quando aceitou essa versão.</param>
/// <param name="NeedsAcceptance">Verdadeiro se o usuário ainda não aceitou a versão atual.</param>
public sealed record ConfidentialTermResponse(
    string Term,
    int Version,
    string Title,
    string Text,
    int? AcceptedVersion,
    DateTimeOffset? AcceptedAt,
    bool NeedsAcceptance);

/// <summary>Aceite do termo. A versão precisa ser a atual (a que o app mostrou).</summary>
public sealed record AcceptTermRequest(int Version);
