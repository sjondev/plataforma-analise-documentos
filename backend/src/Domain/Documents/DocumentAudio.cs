using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Documents;

public enum AudioStatus
{
    Queued,
    Generating,
    Ready,
    Failed,
}

/// <summary>
/// Áudio (MP3) gerado no servidor a partir do texto de um intervalo de páginas: o documento inteiro ou um capítulo.
/// Fica guardado para a pessoa baixar e ouvir offline quantas vezes quiser, sem gerar de novo.
/// </summary>
public sealed class DocumentAudio : Entity, IOwnedResource
{
    public const int MaxTitleLength = 200;

    private DocumentAudio()
    {
    }

    public DocumentAudio(Guid documentId, Guid ownerId, int pageStart, int pageEnd, string? title, string provider, string voice, double speed, DateTimeOffset now, bool isPaid = false, int estimatedCharacters = 0)
    {
        if (pageStart < 1 || pageEnd < pageStart)
        {
            throw new ArgumentException("Intervalo de páginas inválido.", nameof(pageStart));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(voice);
        DocumentId = documentId;
        OwnerId = ownerId;
        PageStart = pageStart;
        PageEnd = pageEnd;
        Title = string.IsNullOrWhiteSpace(title) ? null : Truncate(title.Trim(), MaxTitleLength);
        Provider = provider;
        Voice = voice;
        Speed = speed;
        IsPaid = isPaid;
        CharacterCount = Math.Max(0, estimatedCharacters);
        Status = AudioStatus.Queued;
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public int PageStart { get; private set; }

    public int PageEnd { get; private set; }

    /// <summary>Nome do capítulo (quando a pessoa escolheu um capítulo do sumário do PDF).</summary>
    public string? Title { get; private set; }

    /// <summary>Quem gerou a voz: "Local" (Piper, grátis), "Http" (serviço de voz externo) ou "Azure" (voz neural paga).</summary>
    public string Provider { get; private set; } = string.Empty;

    public string Voice { get; private set; } = string.Empty;

    /// <summary>Velocidade da fala (1 = normal).</summary>
    public double Speed { get; private set; }

    public AudioStatus Status { get; private set; }

    public int ProgressPercent { get; private set; }

    /// <summary>Onde o MP3 ficou guardado (só quando pronto).</summary>
    public string? StorageKey { get; private set; }

    public long SizeBytes { get; private set; }

    public double DurationSeconds { get; private set; }

    /// <summary>Quantos caracteres de texto viraram áudio (base para custo, se um dia for uma voz paga).</summary>
    public int CharacterCount { get; private set; }

    /// <summary>Voz paga (cobrada por caractere): entra na cota mensal de cada pessoa.</summary>
    public bool IsPaid { get; private set; }

    /// <summary>Páginas sem texto (imagem sem OCR) que ficaram de fora do áudio.</summary>
    public int SkippedPages { get; private set; }

    public string? FailureReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public void Start()
    {
        Status = AudioStatus.Generating;
        ProgressPercent = 0;
        FailureReason = null;
    }

    public void ReportProgress(int percent) => ProgressPercent = Math.Clamp(percent, 0, 99);

    public void Complete(string storageKey, long sizeBytes, double durationSeconds, int characters, int skippedPages, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        StorageKey = storageKey;
        SizeBytes = sizeBytes;
        DurationSeconds = durationSeconds;
        CharacterCount = characters;
        SkippedPages = skippedPages;
        Status = AudioStatus.Ready;
        ProgressPercent = 100;
        FailureReason = null;
        CompletedAt = now;
    }

    public void Fail(string reason, DateTimeOffset now)
    {
        Status = AudioStatus.Failed;
        FailureReason = Truncate(reason, 500);
        CompletedAt = now;
    }

    /// <summary>Volta para a fila (nova tentativa depois de falha).</summary>
    public void Retry(DateTimeOffset now)
    {
        Status = AudioStatus.Queued;
        ProgressPercent = 0;
        FailureReason = null;
        CreatedAt = now;
        CompletedAt = null;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
