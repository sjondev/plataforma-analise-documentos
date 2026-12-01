using System.Text.Json;
using AnaliseDocumentos.Infrastructure.Configuration;
using AnaliseDocumentos.Infrastructure.Security;
using nClam;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AnaliseDocumentos.Api.Health;

/// <summary>
/// /health/live: o processo está de pé (sem checar dependências; usado para reiniciar o container).
/// /health/ready: o processo consegue atender (checa SQL Server, Redis, RabbitMQ, storage e antivírus configurados).
/// </summary>
public static class HealthCheckSetup
{
    public const string ReadyTag = "ready";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddPlatformHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        var connections = configuration.GetSection(ConnectionStringsOptions.Section).Get<ConnectionStringsOptions>() ?? new();
        var storage = configuration.GetSection(StorageOptions.Section).Get<StorageOptions>() ?? new();
        var timeout = TimeSpan.FromSeconds(5);

        // As conexões já são validadas na inicialização (ValidateOnStart); aqui só registramos as verificações.
        var checks = services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

        if (!string.IsNullOrWhiteSpace(connections.SqlServer))
        {
            checks.AddSqlServer(connections.SqlServer, name: "sqlserver", tags: [ReadyTag], timeout: timeout);
        }

        if (!string.IsNullOrWhiteSpace(connections.Redis))
        {
            checks.AddRedis(connections.Redis, name: "redis", tags: [ReadyTag], timeout: timeout);
        }

        // RabbitMQ: o próprio MassTransit registra "masstransit-bus" (tag "ready"), que reflete a conexão real do barramento.
        var storageHealth = string.IsNullOrWhiteSpace(storage.HealthUrl) ? storage.ServiceUrl : storage.HealthUrl;
        if (Uri.TryCreate(storageHealth, UriKind.Absolute, out var storageUri))
        {
            checks.AddUrlGroup(storageUri, name: "storage", tags: [ReadyTag], timeout: timeout);
        }

        var malware = configuration.GetSection(MalwareScanOptions.Section).Get<MalwareScanOptions>() ?? new();
        if (!string.IsNullOrWhiteSpace(malware.Host))
        {
            checks.AddAsyncCheck(
                "antivirus",
                async ct =>
                {
                    try
                    {
                        var ok = await new ClamClient(malware.Host, malware.Port).PingAsync(ct);
                        return ok ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("clamd não respondeu ao PING.");
                    }
                    catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException)
                    {
                        return HealthCheckResult.Unhealthy("clamd inacessível.");
                    }
                },
                tags: [ReadyTag],
                timeout: timeout);
        }

        return services;
    }

    public static IEndpointRouteBuilder MapPlatformHealthChecks(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = c => c.Tags.Contains("live"),
            ResponseWriter = WriteAsync,
        }).AllowAnonymous();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = c => c.Tags.Contains(ReadyTag) || c.Tags.Contains("live"),
            ResponseWriter = WriteAsync,
        }).AllowAnonymous();
        return app;
    }

    private static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        // Não expõe mensagens de exceção (podem conter host ou usuário do banco).
        var body = new
        {
            status = report.Status.ToString(),
            durationMs = (int)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                durationMs = (int)e.Value.Duration.TotalMilliseconds,
            }),
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }
}
