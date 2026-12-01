using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using AnaliseDocumentos.Application.Common.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>
/// Sobe a API contra serviços reais em containers (SQL Server, Redis, RabbitMQ e storage S3).
/// Nada é simulado: se o teste passa aqui, a integração funciona.
/// </summary>
public sealed class PlatformFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string StorageAccessKey = "teste";
    private const string StorageSecretKey = "teste-segredo";

    private readonly MsSqlContainer _sql = new MsSqlBuilder().WithImage("mcr.microsoft.com/mssql/server:2022-CU16-ubuntu-22.04").Build();
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7.4-alpine").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder().WithImage("rabbitmq:3.13-management-alpine").Build();
    private readonly IContainer _storage = new ContainerBuilder()
        .WithImage("chrislusf/seaweedfs:3.80")
        .WithCommand("server", "-s3", "-dir=/data")
        .WithPortBinding(8333, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8333).ForPath("/healthz")))
        .Build();

    public CapturingEmailSender Emails { get; } = new();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_sql.StartAsync(), _redis.StartAsync(), _rabbit.StartAsync(), _storage.StartAsync());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await Task.WhenAll(_sql.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask(), _rabbit.DisposeAsync().AsTask(), _storage.DisposeAsync().AsTask());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var storageUrl = $"http://{_storage.Hostname}:{_storage.GetMappedPublicPort(8333)}";
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:SqlServer", _sql.GetConnectionString());
        builder.UseSetting("ConnectionStrings:Redis", _redis.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", _rabbit.GetConnectionString());
        builder.UseSetting("Storage:ServiceUrl", storageUrl);
        builder.UseSetting("Storage:HealthUrl", storageUrl + "/healthz");
        builder.UseSetting("Storage:AccessKey", StorageAccessKey);
        builder.UseSetting("Storage:SecretKey", StorageSecretKey);
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "true");
        builder.UseSetting("Email:Host", "smtp.invalido");
        builder.UseSetting("Email:FromAddress", "nao-responda@exemplo.com");
        builder.UseSetting("App:FrontendBaseUrl", "https://app.exemplo.com");
        builder.UseSetting("Security:AllowedOrigins:0", "https://app.exemplo.com");
        // Limites altos para os testes comuns; o teste de rate limit sobe uma instância com limite baixo.
        builder.UseSetting("Security:RequestsPerMinute", "100000");
        builder.UseSetting("Security:AuthAttemptsPerMinute", "10000");
        builder.ConfigureServices(services =>
        {
            services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, TestEndpoints>();
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }
}

[CollectionDefinition(Name)]
public sealed class PlatformTestGroup : ICollectionFixture<PlatformFactory>
{
    public const string Name = "Plataforma";
}
