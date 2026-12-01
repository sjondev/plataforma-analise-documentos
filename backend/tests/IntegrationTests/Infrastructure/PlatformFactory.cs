extern alias worker;

using DotNet.Testcontainers.Builders;
using worker::AnaliseDocumentos.Workers.Processing;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using AnaliseDocumentos.Application.Common.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>
/// Sobe a API contra serviços reais em containers (SQL Server, Redis, RabbitMQ, storage S3 e ClamAV)
/// e roda também o worker de verdade, no mesmo processo.
/// Nada é simulado: se o teste passa aqui, a integração funciona.
/// </summary>
public sealed class PlatformFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string StorageAccessKey = "teste";
    private const string StorageSecretKey = "teste-segredo";

    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU16-ubuntu-22.04").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7.4-alpine").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:3.13-management-alpine").Build();
    private readonly IContainer _storage = new ContainerBuilder("chrislusf/seaweedfs:3.80")
        .WithCommand("server", "-s3", "-dir=/data")
        .WithPortBinding(8333, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8333).ForPath("/healthz")))
        .Build();

    // Antivírus real (a imagem já vem com as assinaturas; leva ~1 min para carregar).
    private readonly IContainer _clamav = new ContainerBuilder("clamav/clamav:1.4")
        .WithEntrypoint("/bin/sh", "-c", "echo 'StreamMaxLength 110M' >> /etc/clamav/clamd.conf && exec /init")
        .WithPortBinding(3310, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("socket found, clamd started", o => o.WithTimeout(TimeSpan.FromMinutes(5))))
        .Build();

    private IHost? _worker;

    public CapturingEmailSender Emails { get; } = new();

    /// <summary>Serviços do worker (para inspecionar o armazenamento nos testes).</summary>
    public IServiceProvider WorkerServices => _worker!.Services;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_sql.StartAsync(), _redis.StartAsync(), _rabbit.StartAsync(), _storage.StartAsync(), _clamav.StartAsync());

        // Cria a API (aplica as migrations) antes de subir o worker de verdade, no mesmo processo.
        _ = Server;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(Settings());
        builder.Services.AddDocumentWorker(builder.Configuration);
        _worker = builder.Build();
        await _worker.StartAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        if (_worker is not null)
        {
            await _worker.StopAsync();
            _worker.Dispose();
        }

        await DisposeAsync();
        await Task.WhenAll(
            _sql.DisposeAsync().AsTask(),
            _redis.DisposeAsync().AsTask(),
            _rabbit.DisposeAsync().AsTask(),
            _storage.DisposeAsync().AsTask(),
            _clamav.DisposeAsync().AsTask());
    }

    private Dictionary<string, string?> Settings()
    {
        var storageUrl = $"http://{_storage.Hostname}:{_storage.GetMappedPublicPort(8333)}";
        return new()
        {
            ["ConnectionStrings:SqlServer"] = _sql.GetConnectionString(),
            ["ConnectionStrings:Redis"] = _redis.GetConnectionString(),
            ["ConnectionStrings:RabbitMq"] = _rabbit.GetConnectionString(),
            ["Storage:ServiceUrl"] = storageUrl,
            ["Storage:HealthUrl"] = storageUrl + "/healthz",
            ["Storage:Bucket"] = "documentos",
            ["Storage:AccessKey"] = StorageAccessKey,
            ["Storage:SecretKey"] = StorageSecretKey,
            ["MalwareScan:Host"] = _clamav.Hostname,
            ["MalwareScan:Port"] = _clamav.GetMappedPublicPort(3310).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Database:ApplyMigrationsOnStartup"] = "true",
            ["Email:Host"] = "smtp.invalido",
            ["Email:FromAddress"] = "nao-responda@exemplo.com",
            ["App:FrontendBaseUrl"] = "https://app.exemplo.com",
            ["Security:AllowedOrigins:0"] = "https://app.exemplo.com",
            // Limites altos para os testes comuns; o teste de rate limit sobe uma instância com limite baixo.
            ["Security:RequestsPerMinute"] = "100000",
            ["Security:AuthAttemptsPerMinute"] = "10000",
            ["Worker:DocumentTimeout"] = "00:01:00",
        };
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (key, value) in Settings())
        {
            builder.UseSetting(key, value);
        }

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
