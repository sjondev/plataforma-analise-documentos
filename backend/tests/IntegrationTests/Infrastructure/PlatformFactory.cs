extern alias worker;

using DotNet.Testcontainers.Builders;
using worker::AnaliseDocumentos.Workers.Processing;
using AnaliseDocumentos.Infrastructure.Ai;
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
/// Só a IA é simulada (<see cref="FakeAiChatClient"/>, não há chave de API nos testes); o resto é real.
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

    // Busca do chat: banco vetorial e modelo de embeddings multilíngue reais.
    private readonly IContainer _qdrant = new ContainerBuilder("qdrant/qdrant:v1.15.5")
        .WithPortBinding(6334, true)
        .WithPortBinding(6333, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(6333).ForPath("/readyz")))
        .Build();

    private readonly IContainer _embeddings = new ContainerBuilder("semitechnologies/transformers-inference:sentence-transformers-paraphrase-multilingual-MiniLM-L12-v2")
        .WithEnvironment("ENABLE_CUDA", "0")
        .WithPortBinding(8080, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/.well-known/ready").ForStatusCode(System.Net.HttpStatusCode.NoContent), o => o.WithTimeout(TimeSpan.FromMinutes(3))))
        .Build();

    // Voz real (Piper, português) do áudio baixável. Construída a partir de docker/tts; TTS_TEST_IMAGE usa uma imagem
    // já pronta (ex.: quando o build não alcança a internet).
    private IContainer _tts = null!;

    private IHost? _worker;

    /// <summary>Azure de mentira: registra cada pedido de voz paga e responde com a fala do Piper real.</summary>
    public FakeAzureSpeech Azure { get; } = new();

    private void UseFakeAzure(IServiceCollection services) =>
        services.ConfigureAll<Microsoft.Extensions.Http.HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b =>
        {
            if (b.Name == "AzureTextToSpeech")
            {
                b.PrimaryHandler = Azure.Handler(new Uri($"http://{_tts.Hostname}:{_tts.GetMappedPublicPort(8080)}/"));
            }
        }));

    /// <summary>Provedor de IA de teste (o único serviço simulado: não há chave de API nos testes).</summary>
    public FakeAiChatClient Ai { get; } = new();

    public CapturingEmailSender Emails { get; } = new();

    /// <summary>Serviços do worker (para inspecionar o armazenamento nos testes).</summary>
    public IServiceProvider WorkerServices => _worker!.Services;

    public async Task InitializeAsync()
    {
        _tts = new ContainerBuilder(await TtsImageAsync())
            .WithPortBinding(8080, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/health"), o => o.WithTimeout(TimeSpan.FromMinutes(2))))
            .Build();
        await Task.WhenAll(_sql.StartAsync(), _redis.StartAsync(), _rabbit.StartAsync(), _storage.StartAsync(), _clamav.StartAsync(), _qdrant.StartAsync(), _embeddings.StartAsync(), _tts.StartAsync());

        // Cria a API (aplica as migrations) antes de subir o worker de verdade, no mesmo processo.
        _ = Server;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(Settings());
        builder.Services.AddDocumentWorker(builder.Configuration);
        builder.Services.AddKeyedSingleton<Microsoft.Extensions.AI.IChatClient>(AiChatClientHolder.OverrideKey, Ai);
        UseFakeAzure(builder.Services);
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
            _clamav.DisposeAsync().AsTask(),
            _qdrant.DisposeAsync().AsTask(),
            _embeddings.DisposeAsync().AsTask(),
            _tts.DisposeAsync().AsTask());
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
            ["Worker:DocumentTimeout"] = "00:02:00",
            ["Qdrant:Host"] = _qdrant.Hostname,
            ["Qdrant:Port"] = _qdrant.GetMappedPublicPort(6334).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Embeddings:LocalUrl"] = $"http://{_embeddings.Hostname}:{_embeddings.GetMappedPublicPort(8080)}",
            ["Ai:Provider"] = "Anthropic",
            // Cota baixa para o teste de limite (cada chamada simulada custa ~US$ 0,008 com o preço do Claude Opus 5.5).
            ["Ai:MonthlyBudgetUsdPerUser"] = "0.06",
            ["Security:AiRequestsPerMinute"] = "1000",
            ["Tts:LocalUrl"] = $"http://{_tts.Hostname}:{_tts.GetMappedPublicPort(8080)}",
            // Partes pequenas para o teste passar pelo caminho de várias partes concatenadas.
            ["Tts:MaxCharactersPerRequest"] = "300",
            // Voz paga com uma Azure de mentira (FakeAzureSpeech), que gera a fala com o Piper real. Cota baixa para o teste.
            ["Tts:Azure:Key"] = FakeAzureSpeech.Key,
            ["Tts:Azure:Endpoint"] = "http://azure-falsa.teste/",
            ["Audio:PaidCharactersPerUserPerMonth"] = "300",
        };
    }

    private static async Task<string> TtsImageAsync()
    {
        var prebuilt = Environment.GetEnvironmentVariable("TTS_TEST_IMAGE");
        if (!string.IsNullOrWhiteSpace(prebuilt))
        {
            return prebuilt;
        }

        var image = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(CommonDirectoryPath.GetGitDirectory(), "docker/tts")
            .WithName("analise-documentos-tts:teste")
            .WithCleanUp(false)
            .Build();
        await image.CreateAsync();
        return image.FullName;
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
            services.AddKeyedSingleton<Microsoft.Extensions.AI.IChatClient>(AiChatClientHolder.OverrideKey, Ai);
            UseFakeAzure(services);
        });
    }
}

[CollectionDefinition(Name)]
public sealed class PlatformTestGroup : ICollectionFixture<PlatformFactory>
{
    public const string Name = "Plataforma";
}
