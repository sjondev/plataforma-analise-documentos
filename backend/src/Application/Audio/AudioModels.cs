using FluentValidation;
using AnaliseDocumentos.Domain.Documents;

namespace AnaliseDocumentos.Application.Audio;

/// <summary>
/// Pedido de áudio. Sem páginas = documento inteiro. Para um capítulo, informe as páginas (e o nome do capítulo em title).
/// voice e speed são opcionais (voz padrão do servidor, velocidade normal).
/// </summary>
public sealed record CreateAudioRequest(int? PageStart = null, int? PageEnd = null, string? Title = null, string? Voice = null, double? Speed = null);

public sealed class CreateAudioRequestValidator : AbstractValidator<CreateAudioRequest>
{
    public CreateAudioRequestValidator()
    {
        RuleFor(r => r.PageStart).GreaterThanOrEqualTo(1).WithMessage("A página inicial começa em 1.");
        RuleFor(r => r.PageEnd).GreaterThanOrEqualTo(r => r.PageStart ?? 1).WithMessage("A página final não pode ser antes da inicial.");
        RuleFor(r => r.Title).MaximumLength(DocumentAudio.MaxTitleLength);
        RuleFor(r => r.Voice).MaximumLength(100);
        RuleFor(r => r.Speed).InclusiveBetween(0.5, 2.0).WithMessage("A velocidade deve ficar entre 0,5x e 2x.");
    }
}

public sealed record AudioResponse(
    Guid Id,
    Guid DocumentId,
    int PageStart,
    int PageEnd,
    string? Title,
    string Provider,
    string Voice,
    double Speed,
    bool IsPaid,
    AudioStatus Status,
    int ProgressPercent,
    long SizeBytes,
    double DurationSeconds,
    int SkippedPages,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

/// <summary>Situação do serviço de voz para a interface: se está no ar e quais vozes oferece.</summary>
/// <summary>Áudio do documento inteiro, para o botão "Baixar áudio" da biblioteca (um por documento).</summary>
public sealed record LibraryAudioResponse(Guid DocumentId, Guid AudioId, AudioStatus Status, int ProgressPercent, double DurationSeconds, long SizeBytes, string? FailureReason);

public sealed record AudioStatusResponse(bool Available, string Provider, string? Reason, IReadOnlyList<TextToSpeechVoice> Voices, PaidVoiceQuota? PaidQuota);

/// <summary>Uso do mês nas vozes pagas (só aparece quando há voz paga configurada).</summary>
public sealed record PaidVoiceQuota(int UsedCharacters, int LimitCharacters);

public sealed record AudioFile(Domain.Documents.DocumentAudio Audio, Common.Storage.StoredObject? File, string FileName, long TotalLength, bool RangeNotSatisfiable);

/// <summary>Pede ao worker para gerar um áudio.</summary>
public sealed record GenerateDocumentAudio(Guid AudioId, Guid OwnerId);

/// <summary>Gerar áudio com uma voz online (paga ou serviço de voz externo): vai para o worker de IA, que tem internet.</summary>
public sealed record GenerateOnlineDocumentAudio(Guid AudioId, Guid OwnerId);

/// <summary>Andamento de um áudio. Repassado ao dono pelo SignalR ("audioProgress").</summary>
public sealed record DocumentAudioChanged(Guid AudioId, Guid DocumentId, Guid OwnerId, string Status, int ProgressPercent, string? FailureReason);

public static class AudioMapping
{
    public static AudioResponse ToResponse(this DocumentAudio a) => new(
        a.Id, a.DocumentId, a.PageStart, a.PageEnd, a.Title, a.Provider, a.Voice, a.Speed, a.IsPaid, a.Status, a.ProgressPercent,
        a.SizeBytes, a.DurationSeconds, a.SkippedPages, a.FailureReason, a.CreatedAt, a.CompletedAt);

    public static DocumentAudioChanged ToChangedMessage(this DocumentAudio a) =>
        new(a.Id, a.DocumentId, a.OwnerId, a.Status.ToString(), a.ProgressPercent, a.FailureReason);
}
