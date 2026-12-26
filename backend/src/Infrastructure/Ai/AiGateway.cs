using System.ClientModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic.Exceptions;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Observability;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using AiChatRole = Microsoft.Extensions.AI.ChatRole;

namespace AnaliseDocumentos.Infrastructure.Ai;

/// <summary>
/// Implementação única do <see cref="IAiGateway"/>, igual para todos os conectores (Claude, OpenAI):
/// confere a cota antes, chama o modelo pelo <see cref="IChatClient"/>, registra tokens e custo depois,
/// e traduz erros do provedor em erros da plataforma.
/// </summary>
internal sealed partial class AiGateway(
    AiChatClientHolder holder,
    IAiBudget budget,
    IOptions<AiOptions> options,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<AiGateway> logger) : IAiGateway
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public AiStatus Status => holder.Status;

    public async Task<AiTextResult> CompleteAsync(AiRequest request, CancellationToken ct)
    {
        var client = await PrepareAsync(request, ct);
        var response = await CallAsync(request, () => client.GetResponseAsync(BuildMessages(request), BuildOptions(request, null), ct), ct);
        var usage = await RecordAsync(request, response.Usage, ct);
        EnsureNotRefused(response.FinishReason);
        return new AiTextResult(response.Text, holder.ProviderName, holder.Model!, usage, response.FinishReason == ChatFinishReason.Length);
    }

    public async Task<AiStructuredResult<T>> CompleteStructuredAsync<T>(AiRequest request, CancellationToken ct)
        where T : class
    {
        var client = await PrepareAsync(request, ct);
        var schema = AIJsonUtilities.CreateJsonSchema(typeof(T), serializerOptions: JsonOptions);
        var format = ChatResponseFormat.ForJsonSchema(schema, typeof(T).Name, "Resposta estruturada");
        var messages = BuildMessages(request);
        long input = 0, output = 0;
        decimal cost = 0;

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var response = await CallAsync(request, () => client.GetResponseAsync(messages, BuildOptions(request, format), ct), ct);
            var usage = await RecordAsync(request, response.Usage, ct);
            input += usage.InputTokens;
            output += usage.OutputTokens;
            cost += usage.CostUsd;
            EnsureNotRefused(response.FinishReason);

            var json = ExtractJson(response.Text);
            try
            {
                var value = JsonSerializer.Deserialize<T>(json, JsonOptions);
                if (value is not null)
                {
                    return new AiStructuredResult<T>(value, holder.ProviderName, holder.Model!, new AiUsageInfo(input, output, cost));
                }
            }
            catch (JsonException e) when (attempt == 1)
            {
                LogInvalidJson(logger, e, request.Operation);
            }
            catch (JsonException e)
            {
                throw new AiInvalidOutputException("A IA devolveu um formato inválido.", e);
            }

            messages.Add(new AiChatMessage(AiChatRole.Assistant, response.Text));
            messages.Add(new AiChatMessage(AiChatRole.User, "A resposta anterior não é um JSON válido no formato pedido. Responda de novo, apenas com o JSON."));
        }

        throw new AiInvalidOutputException("A IA devolveu um formato inválido.");
    }

    public async IAsyncEnumerable<string> StreamAsync(AiRequest request, AiStreamOutcome outcome, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var client = await PrepareAsync(request, ct);
        outcome.Provider = holder.ProviderName;
        outcome.Model = holder.Model!;
        UsageDetails? usage = null;
        ChatFinishReason? finish = null;

        await using var enumerator = client.GetStreamingResponseAsync(BuildMessages(request), BuildOptions(request, null), ct).GetAsyncEnumerator(ct);
        while (true)
        {
            ChatResponseUpdate update;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    break;
                }

                update = enumerator.Current;
            }
            catch (Exception e) when (IsTransient(e, ct))
            {
                LogProviderError(logger, e, request.Operation);
                throw AiErrors.ProviderUnavailable();
            }

            finish = update.FinishReason ?? finish;
            foreach (var content in update.Contents)
            {
                if (content is UsageContent u)
                {
                    usage = u.Details;
                }
            }

            if (!string.IsNullOrEmpty(update.Text))
            {
                yield return update.Text;
            }
        }

        outcome.Usage = await RecordAsync(request, usage, CancellationToken.None);
        outcome.Truncated = finish == ChatFinishReason.Length;
        outcome.Refused = finish == ChatFinishReason.ContentFilter;
    }

    private async Task<IChatClient> PrepareAsync(AiRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var client = holder.Client ?? throw AiErrors.NotConfigured();
        await budget.EnsureAvailableAsync(request.UserId, ct);
        return client;
    }

    private async Task<ChatResponse> CallAsync(AiRequest request, Func<Task<ChatResponse>> call, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var response = await call();
            Telemetry.AiDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, Tag("operacao", request.Operation), Tag("modelo", holder.Model));
            return response;
        }
        catch (Exception e) when (CountError(request) && IsTransient(e, ct))
        {
            LogProviderError(logger, e, "call");
            throw new AiTransientException("O serviço de IA não respondeu agora.", e);
        }
        catch (Exception e) when (IsAuthError(e))
        {
            LogProviderError(logger, e, "auth");
            throw AiErrors.KeyRejected();
        }
    }

    private async Task<AiUsageInfo> RecordAsync(AiRequest request, UsageDetails? usage, CancellationToken ct)
    {
        var input = usage?.InputTokenCount ?? 0;
        var output = usage?.OutputTokenCount ?? 0;
        var price = options.Value.Prices.GetValueOrDefault(holder.Model!);
        var cost = price is null ? 0 : ((input * price.InputPerMillion) + (output * price.OutputPerMillion)) / 1_000_000m;
        var operation = Tag("operacao", request.Operation);
        var model = Tag("modelo", holder.Model);
        Telemetry.AiCalls.Add(1, operation, model, Tag("resultado", "ok"));
        Telemetry.AiTokens.Add(input, operation, model, Tag("tipo", "entrada"));
        Telemetry.AiTokens.Add(output, operation, model, Tag("tipo", "saida"));
        Telemetry.AiCostUsd.Add((double)cost, operation, model);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AiUsages.Add(new AiUsage(request.UserId, request.Operation, holder.ProviderName, holder.Model!, input, output, decimal.Round(cost, 6), request.DocumentId, clock.GetUtcNow()));
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e) when (e is DbUpdateException or OperationCanceledException)
        {
            // Não perder a resposta já paga por causa do registro; o erro fica no log.
            LogUsageNotRecorded(logger, e, request.UserId);
        }

        return new AiUsageInfo(input, output, cost);
    }

    private static KeyValuePair<string, object?> Tag(string key, object? value) => new(key, value);

    /// <summary>Conta a chamada com erro. Usado no filtro do primeiro catch (sempre true), para contar qualquer exceção uma vez.</summary>
    private bool CountError(AiRequest request)
    {
        Telemetry.AiCalls.Add(1, Tag("operacao", request.Operation), Tag("modelo", holder.Model), Tag("resultado", "erro"));
        return true;
    }

    private ChatOptions BuildOptions(AiRequest request, ChatResponseFormat? format) => new()
    {
        ModelId = holder.Model,
        MaxOutputTokens = request.MaxOutputTokens,
        ResponseFormat = format,
    };

    private static List<AiChatMessage> BuildMessages(AiRequest request)
    {
        var messages = new List<AiChatMessage> { new(AiChatRole.System, request.System) };
        foreach (var turn in request.History ?? [])
        {
            messages.Add(new AiChatMessage(turn.FromUser ? AiChatRole.User : AiChatRole.Assistant, turn.Text));
        }

        var contents = new List<AIContent>();
        foreach (var part in request.Content)
        {
            contents.Add(part switch
            {
                AiText t => new TextContent(t.Text),
                AiImage i => new DataContent(i.Png, "image/png"),
                _ => throw new NotSupportedException(part.GetType().Name),
            });
        }

        messages.Add(new AiChatMessage(AiChatRole.User, contents));
        return messages;
    }

    private static void EnsureNotRefused(ChatFinishReason? finish)
    {
        if (finish == ChatFinishReason.ContentFilter)
        {
            throw new AiRefusedException("A IA recusou este pedido pela política de segurança do provedor.");
        }
    }

    /// <summary>Alguns modelos cercam o JSON com ```json ... ```; tira a cerca se houver.</summary>
    internal static string ExtractJson(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("```", StringComparison.Ordinal))
        {
            var firstLine = t.IndexOf('\n', StringComparison.Ordinal);
            var lastFence = t.LastIndexOf("```", StringComparison.Ordinal);
            if (firstLine > 0 && lastFence > firstLine)
            {
                t = t[(firstLine + 1)..lastFence].Trim();
            }
        }

        var start = t.IndexOf('{', StringComparison.Ordinal);
        var end = t.LastIndexOf('}');
        return start >= 0 && end > start ? t[start..(end + 1)] : t;
    }

    private static bool IsTransient(Exception e, CancellationToken ct) => e switch
    {
        OperationCanceledException when ct.IsCancellationRequested => false,
        AnthropicRateLimitException or Anthropic5xxException or AnthropicOverloadedException => true,
        ClientResultException { Status: 429 or >= 500 } => true,
        HttpRequestException or TaskCanceledException or TimeoutException => true,
        _ => false,
    };

    private static bool IsAuthError(Exception e) => e is AnthropicUnauthorizedException or ClientResultException { Status: 401 or 403 };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Erro do provedor de IA em {Operation}")]
    private static partial void LogProviderError(ILogger logger, Exception exception, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "JSON inválido da IA em {Operation}; tentando de novo")]
    private static partial void LogInvalidJson(ILogger logger, Exception exception, string operation);

    [LoggerMessage(Level = LogLevel.Error, Message = "Uso de IA do usuário {UserId} não registrado")]
    private static partial void LogUsageNotRecorded(ILogger logger, Exception exception, Guid userId);
}

/// <summary>Guarda o cliente do conector escolhido (ou nenhum, quando a IA não está configurada).</summary>
public sealed class AiChatClientHolder
{
    /// <summary>Chave de um IChatClient que substitui o conector (usado só nos testes automatizados).</summary>
    public const string OverrideKey = "ai-override";

    public AiChatClientHolder(IOptions<AiOptions> options, [FromKeyedServices(OverrideKey)] IChatClient? overrideClient = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var o = options.Value;
        ProviderName = o.Provider.ToString();
        Model = o.Model;
        if (overrideClient is not null && o.Provider != AiProvider.None)
        {
            Client = overrideClient;
            Model ??= "teste";
            Status = new AiStatus(true, ProviderName, Model, null);
            return;
        }

        if (!o.IsConfigured)
        {
            Status = new AiStatus(false, ProviderName, Model, o.Provider == AiProvider.None
                ? "A IA está desligada nesta instalação (Ai__Provider=None)."
                : o.Provider == AiProvider.OpenAI
                    ? "Falta a chave da OpenAI: defina OPENAI_API_KEY e OPENAI_MODEL no arquivo .env e reinicie a API e o worker de IA."
                    : "Falta a chave da Anthropic (Claude): defina ANTHROPIC_API_KEY no arquivo .env e reinicie a API e o worker de IA.");
            return;
        }

        Client = o.Provider switch
        {
            AiProvider.Anthropic => AiConnectors.Anthropic(o),
            AiProvider.OpenAI => AiConnectors.OpenAI(o),
            _ => null,
        };
        Status = new AiStatus(true, ProviderName, Model, null);
    }

    public IChatClient? Client { get; }

    public string ProviderName { get; }

    public string? Model { get; }

    public AiStatus Status { get; }
}
