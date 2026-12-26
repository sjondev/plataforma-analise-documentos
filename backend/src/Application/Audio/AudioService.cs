using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Application.Audio;

/// <summary>
/// Áudio baixável do "Ouvir": pedir (documento inteiro ou capítulo), acompanhar, baixar e apagar.
/// A geração roda no worker; aqui só valida, enfileira e serve o arquivo pronto.
/// </summary>
public sealed class AudioService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITextToSpeech tts,
    IObjectStorage storage,
    IMessagePublisher publisher,
    IOptions<AudioOptions> options,
    TimeProvider clock)
{
    public async Task<AudioStatusResponse> GetStatusAsync(CancellationToken ct)
    {
        var status = await tts.GetStatusAsync(ct);
        PaidVoiceQuota? quota = null;
        if (status.Voices.Any(v => v.IsPaid))
        {
            quota = new PaidVoiceQuota(await PaidCharactersThisMonthAsync(currentUser.RequiredId, ct), options.Value.PaidCharactersPerUserPerMonth);
        }

        return new AudioStatusResponse(status.Available, status.Provider, status.Reason, status.Voices, quota);
    }

    public async Task<IReadOnlyList<AudioResponse>> ListAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureOwnedAsync(documentId, ownerId, ct);
        var rows = await db.DocumentAudios.AsNoTracking()
            .Where(a => a.DocumentId == documentId && a.OwnerId == ownerId)
            .OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        return rows.Select(a => a.ToResponse()).ToList();
    }

    /// <summary>
    /// Para a biblioteca: o áudio do documento inteiro de cada documento da pessoa (o pronto mais novo; senão o que está
    /// sendo gerado; senão a última falha). Documentos sem esse áudio não aparecem.
    /// </summary>
    public async Task<IReadOnlyList<LibraryAudioResponse>> LibraryAsync(CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var rows = await db.DocumentAudios.AsNoTracking()
            .Where(a => a.OwnerId == ownerId && a.PageStart == 1)
            .Join(db.Documents.Where(d => d.OwnerId == ownerId), a => a.DocumentId, d => d.Id, (a, d) => new { Audio = a, d.PageCount })
            .Where(x => x.Audio.PageEnd == x.PageCount)
            .Select(x => x.Audio)
            .ToListAsync(ct);
        return rows.GroupBy(a => a.DocumentId)
            .Select(g => g.OrderBy(a => a.Status switch
                {
                    AudioStatus.Ready => 0,
                    AudioStatus.Generating => 1,
                    AudioStatus.Queued => 2,
                    _ => 3,
                }).ThenByDescending(a => a.CreatedAt).First())
            .Select(a => new LibraryAudioResponse(a.DocumentId, a.Id, a.Status, a.ProgressPercent, a.DurationSeconds, a.SizeBytes, a.FailureReason))
            .ToList();
    }

    public async Task<AudioResponse> GetAsync(Guid documentId, Guid audioId, CancellationToken ct) =>
        (await FindOwnedAsync(documentId, audioId, ct)).ToResponse();

    /// <summary>
    /// Pede um áudio. Se já existe um igual (mesmas páginas, voz e velocidade) pronto ou em andamento, devolve esse
    /// em vez de gerar de novo. Responde com <c>created = false</c> nesse caso.
    /// </summary>
    public async Task<(AudioResponse Audio, bool Created)> RequestAsync(Guid documentId, CreateAudioRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.AsNoTracking()
            .Where(d => d.Id == documentId && d.OwnerId == ownerId)
            .Select(d => new { d.Status, d.PageCount })
            .SingleOrDefaultAsync(ct) ?? throw DocumentErrors.NotFound();
        if (document.Status != DocumentStatus.Ready || document.PageCount is not { } pageCount)
        {
            throw new ConflictException("O documento ainda está sendo processado. Aguarde terminar para gerar o áudio.");
        }

        var start = request.PageStart ?? 1;
        var end = Math.Min(request.PageEnd ?? pageCount, pageCount);
        if (start > pageCount || end < start)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["pageStart"] = [$"O documento tem {pageCount} páginas."],
            });
        }

        var status = await tts.GetStatusAsync(ct);
        if (!status.Available)
        {
            throw AudioErrors.Unavailable(status.Reason);
        }

        var voice = string.IsNullOrWhiteSpace(request.Voice) ? status.DefaultVoice?.Id : request.Voice.Trim();
        var chosen = status.Voices.FirstOrDefault(v => v.Id == voice);
        if (voice is null || chosen is null)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["voice"] = ["Essa voz não está disponível neste servidor."],
            });
        }

        var speed = Math.Round(request.Speed ?? 1.0, 2);
        var provider = tts.ProviderFor(voice);
        var existing = await db.DocumentAudios
            .Where(a => a.DocumentId == documentId && a.OwnerId == ownerId && a.PageStart == start && a.PageEnd == end
                && a.Provider == provider && a.Voice == voice && a.Speed == speed && a.Status != AudioStatus.Failed)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return (existing.ToResponse(), false);
        }

        var limits = options.Value;
        var active = await db.DocumentAudios.CountAsync(
            a => a.OwnerId == ownerId && (a.Status == AudioStatus.Queued || a.Status == AudioStatus.Generating), ct);
        if (active >= limits.MaxActivePerUser)
        {
            throw new ConflictException($"Você já tem {active} áudios sendo gerados. Aguarde um deles terminar.");
        }

        if (await db.DocumentAudios.CountAsync(a => a.DocumentId == documentId, ct) >= limits.MaxAudiosPerDocument)
        {
            throw new ConflictException($"Este documento já tem {limits.MaxAudiosPerDocument} áudios. Apague algum para gerar outro.");
        }

        var estimated = 0;
        if (chosen.IsPaid)
        {
            // A voz paga cobra por caractere: confere a cota do mês antes de enfileirar (estimativa pelo texto das páginas).
            estimated = await db.DocumentPages.Where(p => p.DocumentId == documentId && p.Number >= start && p.Number <= end && p.Text != null)
                .SumAsync(p => p.Text!.Length, ct);
            var used = await PaidCharactersThisMonthAsync(ownerId, ct);
            if (used + estimated > limits.PaidCharactersPerUserPerMonth)
            {
                throw AudioErrors.PaidQuotaExceeded(used, limits.PaidCharactersPerUserPerMonth, estimated);
            }
        }

        var audio = new DocumentAudio(documentId, ownerId, start, end, request.Title, provider, voice, speed, clock.GetUtcNow(), chosen.IsPaid, estimated);
        db.DocumentAudios.Add(audio);
        await PublishGenerateAsync(audio, ct);
        await db.SaveChangesAsync(ct);
        return (audio.ToResponse(), true);
    }

    /// <summary>Tenta de novo um áudio que falhou.</summary>
    public async Task<AudioResponse> RetryAsync(Guid documentId, Guid audioId, CancellationToken ct)
    {
        var audio = await FindOwnedAsync(documentId, audioId, ct);
        if (audio.Status != AudioStatus.Failed)
        {
            throw new ConflictException("Só é possível tentar de novo um áudio que falhou.");
        }

        if (audio.IsPaid)
        {
            // O que o áudio falho já enviou continua contando; tentar de novo soma a estimativa dele outra vez.
            var used = await PaidCharactersThisMonthAsync(audio.OwnerId, ct);
            var limit = options.Value.PaidCharactersPerUserPerMonth;
            if (used + audio.CharacterCount > limit)
            {
                throw AudioErrors.PaidQuotaExceeded(used, limit, audio.CharacterCount);
            }
        }

        audio.Retry(clock.GetUtcNow());
        await PublishGenerateAsync(audio, ct);
        await db.SaveChangesAsync(ct);
        return audio.ToResponse();
    }

    /// <summary>Apaga o áudio. Se ainda estiver sendo gerado, o worker para na próxima parte.</summary>
    public async Task DeleteAsync(Guid documentId, Guid audioId, CancellationToken ct)
    {
        var audio = await FindOwnedAsync(documentId, audioId, ct);
        db.DocumentAudios.Remove(audio);
        if (audio.StorageKey is not null)
        {
            await publisher.PublishAsync(new DeleteStoredFile(audio.StorageKey), ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Abre o MP3 pronto, inteiro ou um intervalo de bytes (Range), com o nome de arquivo para baixar.</summary>
    public async Task<AudioFile> OpenFileAsync(Guid documentId, Guid audioId, long? from, long? to, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var row = await db.DocumentAudios.AsNoTracking()
            .Where(a => a.Id == audioId && a.DocumentId == documentId && a.OwnerId == ownerId)
            .Join(db.Documents, a => a.DocumentId, d => d.Id, (a, d) => new { Audio = a, d.Title, d.PageCount })
            .SingleOrDefaultAsync(ct) ?? throw AudioErrors.NotFound();
        var audio = row.Audio;
        if (audio.Status != AudioStatus.Ready || audio.StorageKey is null)
        {
            throw new ConflictException("O áudio ainda não está pronto.");
        }

        var name = FileName(row.Title, audio, row.PageCount);
        ByteRange? range = null;
        if (from is not null || to is not null)
        {
            var size = audio.SizeBytes;
            var startByte = from ?? Math.Max(0, size - (to ?? 0));
            var endByte = from is null ? size - 1 : Math.Min(to ?? size - 1, size - 1);
            if (startByte >= size || startByte > endByte)
            {
                return new AudioFile(audio, null, name, size, RangeNotSatisfiable: true);
            }

            range = new ByteRange(startByte, endByte);
        }

        var file = await storage.OpenReadAsync(audio.StorageKey, range, ct)
            ?? throw new NotFoundException("O arquivo deste áudio não foi encontrado.");
        return new AudioFile(audio, file, name, audio.SizeBytes, RangeNotSatisfiable: false);
    }

    /// <summary>Onde o MP3 fica: junto dos outros arquivos do documento (apagado junto com ele).</summary>
    public static string StorageKeyFor(string documentStorageKey, Guid audioId) =>
        $"{PageImages.Prefix(documentStorageKey)}audio/{audioId:N}.mp3";

    internal static string FileName(string documentTitle, DocumentAudio audio, int? pageCount)
    {
        var part = audio.Title is not null
            ? $" - {audio.Title}"
            : audio.PageStart == 1 && (pageCount is null || audio.PageEnd >= pageCount)
                ? string.Empty
                : audio.PageStart == audio.PageEnd ? $" - página {audio.PageStart}" : $" - páginas {audio.PageStart} a {audio.PageEnd}";
        var name = $"{documentTitle}{part}";
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var safe = new string(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (safe.Length > 150)
        {
            safe = safe[..150].Trim();
        }

        return (safe.Length == 0 ? "audio" : safe) + ".mp3";
    }

    /// <summary>Voz local vai para o worker de PDF (sem internet); voz online, para o worker de IA (com internet).</summary>
    private Task PublishGenerateAsync(DocumentAudio audio, CancellationToken ct) =>
        TextToSpeechProviders.IsOnline(audio.Provider)
            ? publisher.PublishAsync(new GenerateOnlineDocumentAudio(audio.Id, audio.OwnerId), ct)
            : publisher.PublishAsync(new GenerateDocumentAudio(audio.Id, audio.OwnerId), ct);

    /// <summary>Caracteres das vozes pagas no mês corrente (UTC), contando os áudios na fila pela estimativa. Falhas não contam.</summary>
    /// <summary>Operação do registro de uso (tabela AiUsage) para os caracteres enviados à voz paga.</summary>
    public const string PaidUsageOperation = "tts";

    /// <summary>
    /// Caracteres da voz paga no mês: o que já foi enviado (registro de uso, que não some quando o áudio ou o documento
    /// é apagado) mais a estimativa dos áudios pagos ainda na fila ou sendo gerados. Durante a geração a parte já
    /// enviada conta duas vezes; fica a favor do limite.
    /// </summary>
    private async Task<int> PaidCharactersThisMonthAsync(Guid ownerId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var sent = await db.AiUsages
            .Where(u => u.UserId == ownerId && u.Operation == PaidUsageOperation && u.CreatedAt >= monthStart)
            .SumAsync(u => u.InputTokens, ct);
        var pending = await db.DocumentAudios
            .Where(a => a.OwnerId == ownerId && a.IsPaid && (a.Status == AudioStatus.Queued || a.Status == AudioStatus.Generating))
            .SumAsync(a => a.CharacterCount, ct);
        return (int)Math.Min(int.MaxValue, sent + pending);
    }

    private async Task<DocumentAudio> FindOwnedAsync(Guid documentId, Guid audioId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.DocumentAudios.SingleOrDefaultAsync(a => a.Id == audioId && a.DocumentId == documentId && a.OwnerId == ownerId, ct)
            ?? throw AudioErrors.NotFound();
    }

    private async Task EnsureOwnedAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.NotFound();
        }
    }
}
