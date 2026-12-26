using AnaliseDocumentos.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Infrastructure.Privacy;

/// <summary>Prazos de guarda dos dados (LGPD: guardar só pelo tempo necessário). Valores em dias.</summary>
public sealed class RetentionOptions
{
    public const string Section = "Privacy";

    /// <summary>Registro de atividades (logins, trocas de senha). 180 dias = prazo mínimo do Marco Civil da Internet (art. 15).</summary>
    public int AuditRetentionDays { get; set; } = 180;

    /// <summary>Contas que nunca confirmaram o e-mail (não entram e não têm documentos).</summary>
    public int UnconfirmedAccountDays { get; set; } = 7;

    /// <summary>Sessões já expiradas ou encerradas.</summary>
    public int EndedSessionDays { get; set; } = 30;

    /// <summary>Registro de uso de IA (tokens e custo), usado para cota e cobrança.</summary>
    public int AiUsageRetentionDays { get; set; } = 400;

    /// <summary>De quanto em quanto tempo a limpeza roda, em horas.</summary>
    public int IntervalHours { get; set; } = 6;
}

/// <summary>Apaga periodicamente o que passou do prazo de guarda. Idempotente: várias instâncias podem rodar juntas.</summary>
public sealed partial class RetentionService(IServiceScopeFactory scopes, IOptions<RetentionOptions> options, TimeProvider clock, ILogger<RetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Espera a API terminar de subir (migrations) antes da primeira limpeza.
        await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(Math.Max(1, options.Value.IntervalHours)), clock);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogFailed(logger, e);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<RetentionResult> RunOnceAsync(CancellationToken ct)
    {
        var o = options.Value;
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var auditCutoff = now.AddDays(-o.AuditRetentionDays);
        var audit = await db.AuditEvents.Where(a => a.OccurredAt < auditCutoff).ExecuteDeleteAsync(ct);
        var sessionCutoff = now.AddDays(-o.EndedSessionDays);
        var sessions = await db.UserSessions.Where(s => s.ExpiresAt < sessionCutoff || s.RevokedAt < sessionCutoff).ExecuteDeleteAsync(ct);
        var aiCutoff = now.AddDays(-o.AiUsageRetentionDays);
        var ai = await db.AiUsages.Where(u => u.CreatedAt < aiCutoff).ExecuteDeleteAsync(ct);
        var accountCutoff = now.AddDays(-o.UnconfirmedAccountDays);
        var accounts = await db.Users.Where(u => !u.EmailConfirmed && u.CreatedAt < accountCutoff && !db.Documents.Any(d => d.OwnerId == u.Id)).ExecuteDeleteAsync(ct);

        var result = new RetentionResult(audit, sessions, ai, accounts);
        LogDone(logger, audit, sessions, ai, accounts);
        return result;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Retenção: apagados {Audit} eventos de auditoria, {Sessions} sessões, {Ai} registros de uso de IA e {Accounts} contas não confirmadas")]
    private static partial void LogDone(ILogger logger, int audit, int sessions, int ai, int accounts);

    [LoggerMessage(Level = LogLevel.Error, Message = "A limpeza de dados vencidos falhou; tenta de novo no próximo ciclo")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

public sealed record RetentionResult(int AuditEvents, int Sessions, int AiUsages, int UnconfirmedAccounts);
