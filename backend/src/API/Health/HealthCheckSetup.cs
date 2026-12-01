using System.Text.Json;
using AnaliseDocumentos.Infrastructure.Configuration;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AnaliseDocumentos.Api.Health;

/// <summary>
/// /health/live: o processo está de pé (sem checar dependências; usado para reiniciar o container).
/// /health/ready: o processo consegue atender (checa SQL Server, Redis, RabbitMQ e storage configurados).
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

        if (Uri.TryCreate(connections.RabbitMq, UriKind.Absolute, out var rabbit))
        {
            checks.AddRabbitMQ(rabbit, name: "rabbitmq", tags: [ReadyTag], timeout: timeout);
        }

        var storageHealth = string.IsNullOrWhiteSpace(storage.HealthUrl) ? storage.ServiceUrl : storage.HealthUrl;
        if (Uri.TryCreate(storageHealth, UriKind.Absolute, out var storageUri))
        {
            checks.AddUrlGroup(storageUri, name: "storage", tags: [ReadyTag], timeout: timeout);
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
