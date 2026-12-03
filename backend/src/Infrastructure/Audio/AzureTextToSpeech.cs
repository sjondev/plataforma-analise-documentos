using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using AnaliseDocumentos.Application.Audio;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Infrastructure.Audio;

/// <summary>
/// Voz neural paga da Azure (Speech, texto em fala). Desligada até ter chave e região (Tts:Azure:Key e Tts:Azure:Region,
/// só por variável de ambiente ou user-secrets). Cobrada por caractere: o app limita por pessoa e por mês
/// (Audio:PaidCharactersPerUserPerMonth). O texto do trecho é enviado à Microsoft para gerar o áudio.
/// </summary>
public sealed class AzureSpeechOptions
{
    /// <summary>Vozes usadas se Tts:Azure:Voices não for informado.</summary>
    public static readonly IReadOnlyList<string> DefaultVoices = ["pt-BR-FranciscaNeural", "pt-BR-AntonioNeural", "pt-BR-ThalitaMultilingualNeural"];

    /// <summary>Chave do recurso Speech. Nunca vai para o navegador nem para o repositório.</summary>
    public string? Key { get; set; }

    /// <summary>Região do recurso (ex.: brazilsouth, eastus).</summary>
    public string? Region { get; set; }

    /// <summary>Endereço completo (opcional; para nuvens soberanas ou testes). Padrão: https://{Region}.tts.speech.microsoft.com/.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>Vozes oferecidas (nomes da Azure, ex.: pt-BR-FranciscaNeural). Vazio = <see cref="DefaultVoices"/>.</summary>
    public string[]? Voices { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Key) && (!string.IsNullOrWhiteSpace(Region) || Endpoint is not null);

    public IReadOnlyList<string> EffectiveVoices => Voices is { Length: > 0 } v ? v : DefaultVoices;

    public Uri EndpointUri() => Endpoint ?? new Uri($"https://{Region!.Trim()}.tts.speech.microsoft.com/");
}

/// <summary>Gera MP3 com as vozes neurais da Azure. Ids das vozes com o prefixo "azure:".</summary>
internal sealed class AzureTextToSpeech(HttpClient http, IOptions<TextToSpeechOptions> options) : ITextToSpeechEngine
{
    public const string Prefix = "azure:";

    // MP3 mono 48 kbps (taxa constante): todas as partes saem no mesmo formato e podem ser emendadas.
    private const string OutputFormat = "audio-24khz-48kbitrate-mono-mp3";
    private const int BitsPerSecond = 48_000;

    private static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pt-BR-FranciscaNeural"] = "Francisca (feminina, neural)",
        ["pt-BR-AntonioNeural"] = "Antônio (masculina, neural)",
        ["pt-BR-ThalitaMultilingualNeural"] = "Thalita (feminina, neural)",
        ["pt-BR-MacerioMultilingualNeural"] = "Macério (masculina, neural)",
        ["pt-BR-BrendaNeural"] = "Brenda (feminina, neural)",
        ["pt-BR-DonatoNeural"] = "Donato (masculina, neural)",
    };

    public string Provider => TextToSpeechProviders.Azure;

    public bool Owns(string voice) => voice.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Não chama a Azure (não gasta nada): com chave configurada, as vozes aparecem como pagas.</summary>
    public Task<TextToSpeechStatus> GetStatusAsync(CancellationToken ct)
    {
        var voices = options.Value.Azure.EffectiveVoices
            .Select(name => new TextToSpeechVoice(
                Prefix + name,
                Friendly.TryGetValue(name, out var friendly) ? friendly : name,
                LanguageOf(name),
                IsDefault: false,
                IsPaid: true))
            .ToList();
        return Task.FromResult(new TextToSpeechStatus(true, Provider, null, voices));
    }

    public async Task<SpeechAudio> SynthesizeAsync(string text, string voice, double speed, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var name = voice[Prefix.Length..];
        if (!options.Value.Azure.EffectiveVoices.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"A voz '{name}' não está liberada em Tts:Azure:Voices.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Value.RequestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, "cognitiveservices/v1")
        {
            Content = new StringContent(Ssml(text, name, speed), Encoding.UTF8, "application/ssml+xml"),
        };
        request.Headers.Add("X-Microsoft-OutputFormat", OutputFormat);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new TextToSpeechUnavailableException("A voz paga (Azure) não respondeu.", e);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            {
                throw new TextToSpeechUnavailableException($"A voz paga (Azure) respondeu {(int)response.StatusCode}.");
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new InvalidOperationException("A Azure recusou a chave da voz paga (Tts:Azure:Key ou região errada).");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"A Azure recusou o pedido de voz ({(int)response.StatusCode}).");
            }

            var mp3 = await response.Content.ReadAsByteArrayAsync(ct);
            return new SpeechAudio(mp3, mp3.Length * 8.0 / BitsPerSecond);
        }
    }

    /// <summary>
    /// SSML do trecho: texto escapado, pausa entre parágrafos ("\n\n") e velocidade relativa (1,25x = "+25%").
    /// </summary>
    internal static string Ssml(string text, string voiceName, double speed)
    {
        var paragraphs = text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => SecurityElement.Escape(p.ReplaceLineEndings(" ")));
        var body = string.Join("<break time=\"700ms\"/>", paragraphs);
        var rate = ((speed - 1) * 100).ToString("+0;-0;+0", CultureInfo.InvariantCulture) + "%";
        var lang = LanguageOf(voiceName);
        return $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"{lang}\">"
            + $"<voice name=\"{SecurityElement.Escape(voiceName)}\"><prosody rate=\"{rate}\">{body}</prosody></voice></speak>";
    }

    private static string LanguageOf(string voiceName)
    {
        var parts = voiceName.Split('-');
        return parts.Length >= 2 ? $"{parts[0]}-{parts[1]}" : "pt-BR";
    }
}
