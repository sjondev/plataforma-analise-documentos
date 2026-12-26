using AnaliseDocumentos.Infrastructure.Configuration;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Infrastructure.Persistence;

public static partial class MigrationRunner
{
    public static async Task ApplyMigrationsIfEnabledAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        if (!options.ApplyMigrationsOnStartup)
        {
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await MigrateWhenReadyAsync(db, Logger(scope.ServiceProvider), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Aplica as migrações pendentes e devolve quais foram aplicadas. Usado pelo deploy de produção
    /// (<c>dotnet AnaliseDocumentos.Api.dll --migrar</c>), que roda as migrações uma vez, antes de trocar a versão.
    /// </summary>
    public static async Task<IReadOnlyList<string>> MigrateAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        await MigrateWhenReadyAsync(db, Logger(scope.ServiceProvider), cancellationToken).ConfigureAwait(false);
        return pending;
    }

    /// <summary>
    /// Logo depois de o SQL Server reiniciar, o banco que já existe fica alguns segundos "em recuperação": o EF acha que
    /// ele não existe, tenta criá-lo e recebe o erro 1801 ("Database ... already exists"); ou o login no banco falha
    /// (4060). A partida a frio da plataforma derrubava a API por isso. Aqui a migração espera o banco ficar pronto,
    /// tentando de novo por até 2 minutos, só nesses erros.
    /// </summary>
    internal static async Task MigrateWhenReadyAsync(DbContext db, ILogger logger, CancellationToken cancellationToken, int attempts = 24, TimeSpan? delay = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception e) when (attempt < attempts && IsDatabaseStarting(e))
            {
                LogDatabaseStarting(logger, (e as SqlException ?? e.InnerException as SqlException)?.Number, attempt + 1, attempts);
                await Task.Delay(delay ?? TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static ILogger Logger(IServiceProvider services) =>
        services.GetService<ILoggerFactory>()?.CreateLogger(typeof(MigrationRunner)) ?? NullLogger.Instance;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Banco ainda iniciando (erro {Error}); nova tentativa de migração {Attempt}/{Attempts}")]
    private static partial void LogDatabaseStarting(ILogger logger, int? error, int attempt, int attempts);

    internal static bool IsDatabaseStarting(Exception e) =>
        (e as SqlException ?? e.InnerException as SqlException) is { } sql && sql.Errors.Cast<SqlError>().Any(x => x.Number is 1801 or 4060 or 922 or 945);
}
