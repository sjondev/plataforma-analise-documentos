using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenAI;
using Qdrant.Client;

namespace AnaliseDocumentos.Infrastructure.Ai;

public static class AiServiceCollectionExtensions
{
    /// <summary>Conectores de IA, cota, embeddings, banco vetorial e cache de resultados.</summary>
    public static IServiceCollection AddAiInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>().Bind(configuration.GetSection(AiOptions.Section))
            .PostConfigure(o =>
            {
                // Preços conhecidos (US$ por milhão de tokens). Valores da configuração têm prioridade.
                o.Prices.TryAdd("claude-opus-5-5", new ModelPrice { InputPerMillion = 4m, OutputPerMillion = 20m });
                o.Prices.TryAdd("claude-sonnet-5-5", new ModelPrice { InputPerMillion = 2m, OutputPerMillion = 10m });
                o.Prices.TryAdd("claude-haiku-5-5", new ModelPrice { InputPerMillion = 0.10m, OutputPerMillion = 0.50m });
            })
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<EmbeddingOptions>().Bind(configuration.GetSection(EmbeddingOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<QdrantOptions>().Bind(configuration.GetSection(QdrantOptions.Section))
            .ValidateDataAnnotations().ValidateOnStart();

        services.AddSingleton<AiChatClientHolder>();
        services.AddSingleton<IAiBudget, AiBudget>();
        services.AddSingleton<IAiGateway, AiGateway>();

        services.AddHttpClient<LocalEmbeddingService>((sp, http) =>
        {
            var o = sp.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
            http.BaseAddress = new Uri(o.LocalUrl.ToString().TrimEnd('/') + "/");
            http.Timeout = TimeSpan.FromSeconds(60);
        });
        services.AddSingleton<IEmbeddingService>(sp =>
        {
            var o = sp.GetRequiredService<IOptions<EmbeddingOptions>>();
            if (o.Value.Provider == EmbeddingProvider.OpenAI)
            {
                var ai = sp.GetRequiredService<IOptions<AiOptions>>().Value;
                var key = ai.OpenAI.ApiKey ?? throw new InvalidOperationException("Embeddings:Provider=OpenAI exige Ai:OpenAI:ApiKey.");
                var generator = new OpenAIClient(new System.ClientModel.ApiKeyCredential(key))
                    .GetEmbeddingClient(o.Value.OpenAIModel)
                    .AsIEmbeddingGenerator();
                return new OpenAiEmbeddingService(generator, o);
            }

            var factory = sp.GetRequiredService<IHttpClientFactory>();
            return new LocalEmbeddingService(factory.CreateClient(nameof(LocalEmbeddingService)), o);
        });

        services.AddSingleton(sp =>
        {
            var o = sp.GetRequiredService<IOptions<QdrantOptions>>().Value;
            return new QdrantClient(o.Host, o.Port, https: false, apiKey: o.ApiKey);
        });
        services.AddSingleton<IVectorIndex, QdrantVectorIndex>();

        services.AddStackExchangeRedisCache(o =>
        {
            o.Configuration = configuration.GetConnectionString("Redis");
            o.InstanceName = "analise:";
        });
        services.AddSingleton<IAiResultCache, RedisAiResultCache>();
        return services;
    }
}
