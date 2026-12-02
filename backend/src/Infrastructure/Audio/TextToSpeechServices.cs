using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using AnaliseDocumentos.Application.Audio;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Infrastructure.Audio;

public enum TextToSpeechProvider
{
    /// <summary>Piper no container "tts": grátis, sem internet, o texto não sai do servidor.</summary>
    Local,

    /// <summary>
    /// Serviço de voz externo, em outro projeto ou servidor (ex.: uma voz treinada por você), que segue o mesmo
    /// contrato do container "tts" (GET /voices e POST /synthesize). Configure Tts:HttpUrl e, se ele exigir, Tts:HttpApiKey.
    /// </summary>
    Http,
}

/// <summary>Motor de voz (seção "Tts").</summary>
public sealed class TextToSpeechOptions
{
    public const string Section = "Tts";

    public TextToSpeechProvider Provider { get; set; } = TextToSpeechProvider.Local;

    /// <summary>Endereço do serviço de voz local.</summary>
    public Uri LocalUrl { get; set; } = new("http://tts:8080");

    /// <summary>Endereço do serviço de voz externo (Provider = Http).</summary>
    public Uri? HttpUrl { get; set; }

    /// <summary>Chave do serviço externo, enviada como "Authorization: Bearer ..." (opcional). Nunca vai para o navegador.</summary>
    public string? HttpApiKey { get; set; }

    /// <summary>Tamanho de cada parte enviada ao motor de voz.</summary>
    [Range(200, 6000)]
    public int MaxCharactersPerRequest { get; set; } = 3000;

    /// <summary>Tempo máximo de uma parte (CPU lenta + parte grande pode levar dezenas de segundos).</summary>
    [Range(typeof(TimeSpan), "00:00:10", "00:30:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(3);
}

/// <summary>
/// Motor de voz por HTTP. Atende os dois provedores, que falam o mesmo contrato (docs/adr/0006-audio-baixavel.md):
/// Local = Piper no container "tts" (grátis, sem internet; o texto não sai do servidor);
/// Http = um serviço de voz externo (ex.: voz própria treinada em outro projeto).
/// </summary>
internal sealed partial class HttpTextToSpeech(HttpClient http, IOptions<TextToSpeechOptions> options, ILogger<HttpTextToSpeech> logger) : ITextToSpeech
{
    public string Provider => options.Value.Provider.ToString();

    public int MaxCharactersPerRequest => options.Value.MaxCharactersPerRequest;

    public async Task<TextToSpeechStatus> GetStatusAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var voices = await http.GetFromJsonAsync<List<VoiceDto>>("voices", timeout.Token) ?? [];
            if (voices.Count == 0)
            {
                return new(false, Provider, "O serviço de voz está no ar, mas sem nenhuma voz instalada.", []);
            }

            return new(true, Provider, null, voices.Select(v => new TextToSpeechVoice(v.Id, v.Name, v.Language, v.Default, v.Paid)).ToList());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            LogUnavailable(logger, e.Message);
            return new(false, Provider, "O serviço de voz está fora do ar agora. Tente de novo em alguns minutos.", []);
        }
    }

    public async Task<SpeechAudio> SynthesizeAsync(string text, string voice, double speed, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Value.RequestTimeout);
        HttpResponseMessage response;
        try
        {
            // Corpo com tamanho conhecido (Content-Length): servidores simples não aceitam envio em partes (chunked).
            using var body = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(new { text, voice, speed }), System.Text.Encoding.UTF8, "application/json");
            response = await http.PostAsync("synthesize", body, timeout.Token);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new TextToSpeechUnavailableException("O serviço de voz não respondeu.", e);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            {
                throw new TextToSpeechUnavailableException($"O serviço de voz respondeu {(int)response.StatusCode}.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"O serviço de voz recusou o pedido ({(int)response.StatusCode}): {detail}");
            }

            var mp3 = await response.Content.ReadAsByteArrayAsync(ct);
            var seconds = response.Headers.TryGetValues("X-Audio-Seconds", out var values)
                && double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 0;
            return new SpeechAudio(mp3, seconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Serviço de voz indisponível: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);

    private sealed record VoiceDto(string Id, string Name, string Language, bool Default, bool Paid = false);
}

public static class TextToSpeechServiceCollectionExtensions
{
    /// <summary>
    /// Registra o motor de voz conforme Tts:Provider (Local ou Http). Uma voz paga com API própria (OpenAI, Azure) entra
    /// como nova implementação de <see cref="ITextToSpeech"/> e um valor novo no enum (ver docs/adr/0006-audio-baixavel.md).
    /// </summary>
    public static IServiceCollection AddTextToSpeech(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TextToSpeechOptions>().Bind(configuration.GetSection(TextToSpeechOptions.Section))
            .ValidateDataAnnotations()
            .Validate(o => o.Provider != TextToSpeechProvider.Http || o.HttpUrl is { IsAbsoluteUri: true }, "Tts:Provider=Http exige Tts:HttpUrl (endereço do serviço de voz).")
            .ValidateOnStart();
        services.AddHttpClient<ITextToSpeech, HttpTextToSpeech>((sp, http) =>
        {
            var o = sp.GetRequiredService<IOptions<TextToSpeechOptions>>().Value;
            var url = o.Provider == TextToSpeechProvider.Http ? o.HttpUrl! : o.LocalUrl;
            http.BaseAddress = new Uri(url.ToString().TrimEnd('/') + "/");
            http.Timeout = Timeout.InfiniteTimeSpan; // o limite é por chamada (RequestTimeout)
            if (o.Provider == TextToSpeechProvider.Http && !string.IsNullOrWhiteSpace(o.HttpApiKey))
            {
                http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", o.HttpApiKey);
            }
        });
        return services;
    }
}
