using System.ComponentModel.DataAnnotations;

namespace AnaliseDocumentos.Infrastructure.Ai;

public enum AiProvider
{
    /// <summary>Sem IA: as telas mostram que a IA não está configurada.</summary>
    None,
    Anthropic,
    OpenAI,
}

/// <summary>Configuração da IA (seção "Ai"). A chave fica só em variável de ambiente ou user-secrets.</summary>
public sealed class AiOptions : IValidatableObject
{
    public const string Section = "Ai";

    /// <summary>Conector usado. Padrão: Claude (Anthropic).</summary>
    public AiProvider Provider { get; set; } = AiProvider.Anthropic;

    public AnthropicOptions Anthropic { get; set; } = new();

    public OpenAIOptions OpenAI { get; set; } = new();

    /// <summary>Limite de gasto de IA por usuário por mês, em dólares. 0 = sem limite.</summary>
    [Range(0, 100000)]
    public decimal MonthlyBudgetUsdPerUser { get; set; } = 5m;

    /// <summary>Preço por milhão de tokens (entrada/saída) de cada modelo, para calcular custo e cota.</summary>
    public Dictionary<string, ModelPrice> Prices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [Range(typeof(TimeSpan), "00:00:10", "00:30:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Analisar gráficos e tabelas automaticamente depois do processamento (gera custo).</summary>
    public bool AutoAnalyzeVisuals { get; set; } = true;

    /// <summary>Máximo de páginas com análise visual por documento (controle de custo).</summary>
    [Range(0, 5000)]
    public int MaxVisualPagesPerDocument { get; set; } = 300;

    public string? ApiKey => Provider switch
    {
        AiProvider.Anthropic => Anthropic.ApiKey,
        AiProvider.OpenAI => OpenAI.ApiKey,
        _ => null,
    };

    public string? Model => Provider switch
    {
        AiProvider.Anthropic => Anthropic.Model,
        AiProvider.OpenAI => OpenAI.Model,
        _ => null,
    };

    public bool IsConfigured => Provider != AiProvider.None && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Model);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Provider == AiProvider.OpenAI && !string.IsNullOrWhiteSpace(OpenAI.ApiKey) && string.IsNullOrWhiteSpace(OpenAI.Model))
        {
            yield return new ValidationResult("Ai:OpenAI:Model é obrigatório quando o provedor é OpenAI.", [nameof(OpenAI)]);
        }

        if (IsConfigured && !Prices.ContainsKey(Model!))
        {
            yield return new ValidationResult(
                $"Informe o preço do modelo '{Model}' em Ai:Prices:{Model}:InputPerMillion e OutputPerMillion (usado para custo e cota).",
                [nameof(Prices)]);
        }
    }
}

public sealed class AnthropicOptions
{
    public string? ApiKey { get; set; }

    /// <summary>Modelo do Claude. Padrão: Claude Opus 5.5.</summary>
    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>Endereço da API. Fixo por padrão para não herdar variáveis do ambiente.</summary>
    public Uri BaseUrl { get; set; } = new("https://api.anthropic.com");
}

public sealed class OpenAIOptions
{
    public string? ApiKey { get; set; }

    /// <summary>Modelo da OpenAI com suporte a imagem (obrigatório ao usar a OpenAI).</summary>
    public string? Model { get; set; }

    public Uri? BaseUrl { get; set; }
}

public sealed class ModelPrice
{
    [Range(0, 10000)]
    public decimal InputPerMillion { get; set; }

    [Range(0, 10000)]
    public decimal OutputPerMillion { get; set; }
}

public enum EmbeddingProvider
{
    /// <summary>Modelo multilíngue rodando num container próprio, sem internet e sem custo por uso.</summary>
    Local,
    OpenAI,
}

/// <summary>Configuração dos embeddings (seção "Embeddings").</summary>
public sealed class EmbeddingOptions
{
    public const string Section = "Embeddings";

    public EmbeddingProvider Provider { get; set; } = EmbeddingProvider.Local;

    /// <summary>Endereço do serviço local de embeddings.</summary>
    public Uri LocalUrl { get; set; } = new("http://embeddings:8080");

    /// <summary>Nome do modelo local (identifica a coleção no banco vetorial).</summary>
    [Required]
    public string LocalModel { get; set; } = "paraphrase-multilingual-MiniLM-L12-v2";

    public string OpenAIModel { get; set; } = "text-embedding-3-small";

    /// <summary>Quantos textos por lote.</summary>
    [Range(1, 256)]
    public int BatchSize { get; set; } = 32;

    /// <summary>Quantas requisições simultâneas ao serviço de embeddings (controle de vazão).</summary>
    [Range(1, 32)]
    public int MaxConcurrency { get; set; } = 4;
}

/// <summary>Banco vetorial (seção "Qdrant").</summary>
public sealed class QdrantOptions
{
    public const string Section = "Qdrant";

    [Required]
    public string Host { get; set; } = "qdrant";

    /// <summary>Porta gRPC.</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 6334;

    public string? ApiKey { get; set; }
}
