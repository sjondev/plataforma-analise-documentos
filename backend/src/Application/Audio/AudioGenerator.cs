using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Application.Audio;

/// <summary>
/// Gera o MP3 de um intervalo de páginas (worker). Lê o texto já extraído (inclusive o do OCR), divide em partes,
/// manda cada parte para o motor de voz e vai gravando num arquivo temporário; no fim, guarda no storage.
/// Os MP3 das partes têm o mesmo formato e são concatenados (é assim que players e navegadores esperam).
/// </summary>
public sealed partial class AudioGenerator(
    IAppDbContext db,
    ITextToSpeech tts,
    IObjectStorage storage,
    IOptions<AudioOptions> options,
    TimeProvider clock,
    ILogger<AudioGenerator> logger)
{
    private const int PagesPerQuery = 50;

    /// <summary>Gera o áudio. <paramref name="progress"/> é chamado a cada mudança de situação ou de porcentagem (para o SignalR).</summary>
    public async Task RunAsync(Guid audioId, Guid ownerId, Func<DocumentAudio, Task> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var audio = await db.DocumentAudios.SingleOrDefaultAsync(a => a.Id == audioId && a.OwnerId == ownerId, ct);
        if (audio is null || audio.Status is AudioStatus.Ready)
        {
            return; // apagado enquanto esperava na fila, ou mensagem repetida
        }

        var document = await db.Documents.AsNoTracking().Where(d => d.Id == audio.DocumentId)
            .Select(d => new { d.StorageKey }).SingleOrDefaultAsync(ct);
        if (document is null)
        {
            return;
        }

        audio.Start();
        await db.SaveChangesAsync(ct);
        await progress(audio);

        var (parts, characters, skipped) = await LoadPartsAsync(audio, ct);
        if (parts.Count == 0)
        {
            audio.Fail(skipped > 0
                ? "Essas páginas não têm texto para ler (são imagens e o OCR não encontrou texto)."
                : "Não há texto nessas páginas.", clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await progress(audio);
            return;
        }

        if (characters > options.Value.MaxCharactersPerAudio)
        {
            audio.Fail($"Texto grande demais para um áudio só ({characters:N0} caracteres). Gere por capítulos ou por intervalo de páginas.", clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await progress(audio);
            return;
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"audio-{audio.Id:N}.mp3");
        string? key = null;
        try
        {
            double seconds = 0;
            var lastPercent = 0;
            var done = 0;
            await using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                for (var i = 0; i < parts.Count; i++)
                {
                    var speech = await tts.SynthesizeAsync(parts[i], audio.Voice, audio.Speed, ct);
                    if (audio.IsPaid)
                    {
                        // Voz paga: cada parte enviada é cobrada, mesmo se o áudio for apagado ou falhar depois. O
                        // registro fica no uso (sem ligação com o áudio nem com o documento), base da cota mensal.
                        db.AiUsages.Add(new AiUsage(audio.OwnerId, AudioService.PaidUsageOperation, audio.Provider, audio.Voice,
                            parts[i].Length, 0, 0m, null, clock.GetUtcNow()));
                        await db.SaveChangesAsync(CancellationToken.None);
                    }

                    await file.WriteAsync(speech.Mp3, ct);
                    seconds += speech.Seconds;
                    done += parts[i].Length;

                    var percent = (int)(done * 100L / characters);
                    if (percent >= lastPercent + 2 && i < parts.Count - 1)
                    {
                        // Confere se a pessoa apagou o áudio no meio do caminho (aí para de gastar CPU).
                        if (!await db.DocumentAudios.AsNoTracking().AnyAsync(a => a.Id == audio.Id, ct))
                        {
                            LogCancelled(logger, audio.Id);
                            return;
                        }

                        lastPercent = percent;
                        audio.ReportProgress(percent);
                        await db.SaveChangesAsync(ct);
                        await progress(audio);
                    }
                }
            }

            key = AudioService.StorageKeyFor(document.StorageKey, audio.Id);
            var size = new FileInfo(tempPath).Length;
            await using (var read = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
            {
                await storage.PutAsync(key, read, "audio/mpeg", ct);
            }

            audio.Complete(key, size, Math.Round(seconds, 1), characters, skipped, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
            LogReady(logger, audio.Id, parts.Count, seconds);
            await progress(audio);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A pessoa apagou o áudio enquanto ele era gerado: descarta o que já subiu.
            LogCancelled(logger, audio.Id);
            if (key is not null)
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    /// <summary>
    /// Texto das páginas do intervalo, preparado para a voz (sem cabeçalho, rodapé, número de página e notas de rodapé)
    /// e dividido em partes. Páginas sem texto são contadas e puladas.
    /// </summary>
    private async Task<(List<string> Parts, int Characters, int Skipped)> LoadPartsAsync(DocumentAudio audio, CancellationToken ct)
    {
        var pages = new List<(string? Text, string? Blocks)>();
        var skipped = 0;
        for (var from = audio.PageStart; from <= audio.PageEnd; from += PagesPerQuery)
        {
            var to = Math.Min(audio.PageEnd, from + PagesPerQuery - 1);
            var rows = await db.DocumentPages.AsNoTracking()
                .Where(p => p.DocumentId == audio.DocumentId && p.Number >= from && p.Number <= to)
                .OrderBy(p => p.Number)
                .Select(p => new { p.Status, p.Text, p.BlocksJson })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                if (row.Status == PageStatus.Done && !string.IsNullOrWhiteSpace(row.Text))
                {
                    pages.Add((row.Text, row.BlocksJson));
                }
                else
                {
                    skipped++;
                }
            }
        }

        // Cabeçalho e rodapé só se repetem em documentos com várias páginas; olha o documento todo do intervalo.
        var repeated = AudioText.RepeatedEdgeLines(pages.Select(p => p.Text).ToList());
        var parts = new List<string>();
        var characters = 0;
        foreach (var (text, blocks) in pages)
        {
            var speakable = AudioText.ForPage(text, blocks, repeated, TextToSpeechProviders.NormalizesText(audio.Provider));
            if (speakable.Length == 0)
            {
                skipped++;
                continue;
            }

            foreach (var part in AudioText.Split(speakable, tts.MaxCharactersPerRequest))
            {
                parts.Add(part);
                characters += part.Length;
            }
        }

        return (parts, characters, skipped);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Áudio {AudioId} pronto: {Parts} partes, {Seconds:0} s")]
    private static partial void LogReady(ILogger logger, Guid audioId, int parts, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Áudio {AudioId} apagado durante a geração; parando")]
    private static partial void LogCancelled(ILogger logger, Guid audioId);
}
