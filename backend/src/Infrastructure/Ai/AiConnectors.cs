using System.ClientModel;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;

namespace AnaliseDocumentos.Infrastructure.Ai;

/// <summary>
/// Conectores de IA. Cada um devolve um <see cref="IChatClient"/> (Microsoft.Extensions.AI), então o resto
/// da plataforma não sabe qual provedor está em uso. Para um provedor novo, basta um método aqui.
/// </summary>
internal static class AiConnectors
{
    /// <summary>Claude, pelo SDK oficial da Anthropic.</summary>
    public static IChatClient Anthropic(AiOptions options)
    {
        var client = new AnthropicClient
        {
            ApiKey = options.Anthropic.ApiKey!,
            BaseUrl = options.Anthropic.BaseUrl.ToString().TrimEnd('/'),
            Timeout = options.RequestTimeout,
            MaxRetries = 2,
        };
        return client.AsIChatClient(options.Anthropic.Model, defaultMaxOutputTokens: 16000);
    }

    /// <summary>OpenAI, pelo SDK oficial + adaptador Microsoft.Extensions.AI.OpenAI.</summary>
    public static IChatClient OpenAI(AiOptions options)
    {
        var clientOptions = new OpenAIClientOptions { NetworkTimeout = options.RequestTimeout };
        if (options.OpenAI.BaseUrl is not null)
        {
            clientOptions.Endpoint = options.OpenAI.BaseUrl;
        }

        return new OpenAIClient(new ApiKeyCredential(options.OpenAI.ApiKey!), clientOptions)
            .GetChatClient(options.OpenAI.Model!)
            .AsIChatClient();
    }
}
