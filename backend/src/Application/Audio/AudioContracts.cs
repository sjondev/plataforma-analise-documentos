using System.ComponentModel.DataAnnotations;
using AnaliseDocumentos.Application.Common.Errors;

namespace AnaliseDocumentos.Application.Audio;

/// <summary>
/// Motor de voz (texto → MP3). Pode juntar mais de um provedor: a voz grátis do servidor (Piper, ou um serviço de voz
/// externo seu) e, se houver chave, uma voz neural paga (Azure). Cada voz pertence a um provedor; o id da voz decide
/// quem gera. Ver docs/adr/0013-audio-baixavel.md.
/// </summary>
public interface ITextToSpeech
{
    /// <summary>Provedor que gera esta voz ("Local", "Http", "Azure"). Gravado em cada áudio.</summary>
    string ProviderFor(string voice);

    /// <summary>Maior trecho de texto aceito por chamada. O gerador divide o documento em partes deste tamanho.</summary>
    int MaxCharactersPerRequest { get; }

    /// <summary>Se o serviço responde e quais vozes oferece. Nunca lança exceção: indisponível vira Available = false.</summary>
    Task<TextToSpeechStatus> GetStatusAsync(CancellationToken ct);

    /// <summary>Gera o MP3 de um trecho. Erros temporários (rede, 5xx) lançam <see cref="TextToSpeechUnavailableException"/>.</summary>
    Task<SpeechAudio> SynthesizeAsync(string text, string voice, double speed, CancellationToken ct);
}

/// <summary>Provedores conhecidos.</summary>
public static class TextToSpeechProviders
{
    /// <summary>Piper no container "tts": a única voz que roda sem internet (o worker de PDF não tem internet).</summary>
    public const string Local = "Local";

    public const string Http = "Http";

    public const string Azure = "Azure";

    /// <summary>Precisa de internet: gerado pelo worker de IA, não pelo worker de PDF.</summary>
    public static bool IsOnline(string provider) => !string.Equals(provider, Local, StringComparison.Ordinal);

    /// <summary>
    /// O container "tts" escreve números, datas, siglas e artigos por extenso sozinho (docker/tts/voz-cadu). Para ele o
    /// backend só limpa o texto. As outras vozes recebem o texto já por extenso.
    /// </summary>
    public static bool NormalizesText(string provider) => string.Equals(provider, Local, StringComparison.Ordinal);
}

public sealed record TextToSpeechVoice(string Id, string Name, string Language, bool IsDefault, bool IsPaid);

public sealed record TextToSpeechStatus(bool Available, string Provider, string? Reason, IReadOnlyList<TextToSpeechVoice> Voices)
{
    public TextToSpeechVoice? DefaultVoice => Voices.FirstOrDefault(v => v.IsDefault) ?? (Voices.Count > 0 ? Voices[0] : null);
}

/// <summary>MP3 de um trecho e a duração em segundos.</summary>
public sealed record SpeechAudio(byte[] Mp3, double Seconds);

/// <summary>O serviço de voz não respondeu ou falhou de forma temporária: o trabalho pode ser repetido.</summary>
public sealed class TextToSpeechUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Limites do áudio baixável (seção "Audio").</summary>
public sealed class AudioOptions
{
    public const string Section = "Audio";

    /// <summary>
    /// Limite de texto por áudio (1 milhão de caracteres ≈ 17 horas de fala ≈ 370 MB de MP3). Documentos maiores
    /// são gerados por capítulos. Se aumentar, aumente também o /tmp do worker no docker-compose.yml.
    /// </summary>
    [Range(1000, 50_000_000)]
    public int MaxCharactersPerAudio { get; set; } = 1_000_000;

    /// <summary>Quantos áudios uma pessoa pode ter na fila ou sendo gerados ao mesmo tempo.</summary>
    [Range(1, 100)]
    public int MaxActivePerUser { get; set; } = 3;

    /// <summary>Quantos áudios cada documento pode guardar.</summary>
    [Range(1, 1000)]
    public int MaxAudiosPerDocument { get; set; } = 30;

    /// <summary>
    /// Caracteres por pessoa por mês nas vozes pagas (a Azure cobra por caractere: ~US$ 16 por milhão nas vozes
    /// neurais). 300 mil ≈ 5 horas de fala ≈ US$ 5. 0 bloqueia as vozes pagas. Se aumentar, aumente também o /tmp do
    /// worker de IA no docker-compose.yml (~22 MB por hora de fala).
    /// </summary>
    [Range(0, 50_000_000)]
    public int PaidCharactersPerUserPerMonth { get; set; } = 300_000;
}

public static class AudioErrors
{
    public const string UnavailableCode = "tts_unavailable";

    public static ServiceUnavailableException Unavailable(string? reason)
    {
        var e = new ServiceUnavailableException(reason ?? "O serviço de voz está fora do ar agora. Tente de novo em alguns minutos.");
        e.Extensions["code"] = UnavailableCode;
        return e;
    }

    public static NotFoundException NotFound() => new("Áudio não encontrado.");

    public static QuotaExceededException PaidQuotaExceeded(int used, int limit, int needed)
    {
        var e = new QuotaExceededException(
            $"Este áudio tem cerca de {needed:N0} caracteres, e restam {Math.Max(0, limit - used):N0} de {limit:N0} no mês nas vozes pagas. "
            + "Gere por capítulos, use a voz grátis ou espere o próximo mês.");
        e.Extensions["code"] = "tts_quota_exceeded";
        return e;
    }
}
