using AnaliseDocumentos.Application.Audio;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Infrastructure.Ai;

/// <summary>Cota mensal por usuário, calculada a partir do registro de uso (tabela AiUsage).</summary>
internal sealed class AiBudget(IServiceScopeFactory scopes, IOptions<AiOptions> options, TimeProvider clock) : IAiBudget
{
    public async Task<AiUsageSummary> SummaryAsync(Guid userId, CancellationToken ct)
    {
        var monthStart = MonthStart();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // A voz paga do áudio também fica nesse registro (caracteres, sem custo em dólar); tem cota própria.
        var totals = await db.AiUsages.Where(u => u.UserId == userId && u.CreatedAt >= monthStart && u.Operation != AudioService.PaidUsageOperation)
            .GroupBy(_ => 1)
            .Select(g => new { Cost = g.Sum(u => u.CostUsd), Tokens = g.Sum(u => u.InputTokens + u.OutputTokens), Count = g.Count() })
            .SingleOrDefaultAsync(ct);
        return new AiUsageSummary(decimal.Round(totals?.Cost ?? 0, 4), options.Value.MonthlyBudgetUsdPerUser, totals?.Tokens ?? 0, totals?.Count ?? 0);
    }

    public async Task EnsureAvailableAsync(Guid userId, CancellationToken ct)
    {
        var limit = options.Value.MonthlyBudgetUsdPerUser;
        if (limit <= 0)
        {
            return;
        }

        var summary = await SummaryAsync(userId, ct);
        if (summary.SpentThisMonthUsd >= limit)
        {
            throw AiErrors.QuotaExceeded(limit);
        }
    }

    private DateTimeOffset MonthStart()
    {
        var now = clock.GetUtcNow();
        return new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
    }
}
