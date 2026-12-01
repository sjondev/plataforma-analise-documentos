using System.Text.Json;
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
        var checks = services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

        if (configuration.GetConnectionString("SqlServer") is { Length: > 0 } sql)
        {
            checks.AddSqlServer(sql, name: "sqlserver", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));
        }

        if (configuration.GetConnectionString("Redis") is { Length: > 0 } redis)
        {
            checks.AddRedis(redis, name: "redis", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));
        }

        if (configuration.GetConnectionString("RabbitMq") is { Length: > 0 } rabbit)
        {
            checks.AddRabbitMQ(new Uri(rabbit), name: "rabbitmq", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));
        }

        if (configuration["Storage:HealthUrl"] is { Length: > 0 } storage)
        {
            checks.AddUrlGroup(new Uri(storage), name: "storage", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));
        }

        return services;
    }

    public static IEndpointRouteBuilder MapPlatformHealthChecks(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = c => c.Tags.Contains("live"),
            ResponseWriter = WriteAsync,
        });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = c => c.Tags.Contains(ReadyTag) || c.Tags.Contains("live"),
            ResponseWriter = WriteAsync,
        });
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
