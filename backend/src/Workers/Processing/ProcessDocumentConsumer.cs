using System.Diagnostics;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Documents;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace AnaliseDocumentos.Workers.Processing;

/// <summary>
/// Extrai o texto de cada página. É idempotente e retomável: páginas já prontas são puladas,
/// documento pronto ou apagado é ignorado. Erros do arquivo (corrompido, com senha, grande demais)
/// falham na hora; erros de infraestrutura são repetidos e, esgotadas as tentativas, vão para a fila de erro.
/// </summary>
public sealed partial class ProcessDocumentConsumer(
    IAppDbContext db,
    IObjectStorage storage,
    IOptions<WorkerOptions> workerOptions,
    IOptions<DocumentOptions> documentOptions,
    TimeProvider clock,
    ILogger<ProcessDocumentConsumer> logger) : IConsumer<ProcessDocument>
{
    public async Task Consume(ConsumeContext<ProcessDocument> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        using var timeout = new CancellationTokenSource(workerOptions.Value.DocumentTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, timeout.Token);
        var ct = linked.Token;

        var document = await db.Documents.Include(d => d.Pages)
            .SingleOrDefaultAsync(d => d.Id == message.DocumentId && d.OwnerId == message.OwnerId, ct);
        if (document is null || document.Status == DocumentStatus.Ready)
        {
            LogSkipped(logger, message.DocumentId);
            return;
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"doc-{document.Id:N}-{Guid.NewGuid():N}.pdf");
        try
        {
            document.StartProcessing(clock.GetUtcNow());
            await SaveAndReportAsync(context, document, force: true, ct);

            await using (var target = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await using var source = await storage.OpenReadAsync(document.StorageKey, null, ct)
                    ?? throw new PermanentProcessingException("O arquivo original não foi encontrado.");
                await source.Content.CopyToAsync(target, ct);
            }

            await ExtractAsync(context, document, tempPath, ct);

            document.BeginFinishing(clock.GetUtcNow());
            document.Complete(clock.GetUtcNow());
            await SaveAndReportAsync(context, document, force: true, ct);
            LogProcessed(logger, document.Id, document.PageCount ?? 0, document.ProcessingAttempts);
        }
        catch (PermanentProcessingException e)
        {
            await FailAsync(context, document, e.Message);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !context.CancellationToken.IsCancellationRequested)
        {
            await FailAsync(context, document, "O processamento demorou mais que o permitido. O arquivo pode ser grande ou complexo demais.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // O documento foi apagado durante o processamento.
            LogDeletedDuringProcessing(logger, document.Id);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    private async Task ExtractAsync(ConsumeContext context, Document document, string path, CancellationToken ct)
    {
        PdfDocument pdf;
        try
        {
            pdf = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new PermanentProcessingException("O PDF está protegido por senha. Remova a senha e envie de novo.");
        }
        catch (Exception e) when (e is PdfDocumentFormatException || (e is not OperationCanceledException and not OutOfMemoryException))
        {
            // O parser lança exceções variadas para arquivos malformados; todas significam "arquivo ruim", não "tente de novo".
            throw new PermanentProcessingException("Não foi possível abrir o PDF. O arquivo pode estar corrompido.");
        }

        using (pdf)
        {
            var count = pdf.NumberOfPages;
            if (count <= 0)
            {
                throw new PermanentProcessingException("O PDF não tem páginas.");
            }

            if (count > documentOptions.Value.MaxPages)
            {
                throw new PermanentProcessingException($"O PDF tem {count} páginas; o limite é {documentOptions.Value.MaxPages}.");
            }

            document.SetPageCount(count, clock.GetUtcNow());
            await SaveAndReportAsync(context, document, force: true, ct);

            foreach (var page in document.Pages.Where(p => p.Status == PageStatus.Pending).OrderBy(p => p.Number).ToList())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    page.SetText(ContentOrderTextExtractor.GetText(pdf.GetPage(page.Number)));
                }
                catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
                {
                    LogPageFailed(logger, e, document.Id, page.Number);
                    page.SetFailed("Não foi possível ler esta página do PDF.");
                }

                document.PageCompleted(clock.GetUtcNow());
                await SaveAndReportAsync(context, document, force: false, ct);
            }
        }
    }

    private long _lastReport;

    /// <summary>Salva sempre (é o que permite retomar) e avisa o navegador no máximo a cada ProgressInterval.</summary>
    private async Task SaveAndReportAsync(ConsumeContext context, Document document, bool force, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var now = Stopwatch.GetTimestamp();
        if (force || Stopwatch.GetElapsedTime(_lastReport, now) >= workerOptions.Value.ProgressInterval)
        {
            _lastReport = now;
            await context.Publish(document.ToProgressMessage(), ct);
        }
    }

    private async Task FailAsync(ConsumeContext context, Document document, string reason)
    {
        LogFailed(logger, document.Id, reason);
        document.Fail(reason, clock.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
            await context.Publish(document.ToProgressMessage(), CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException)
        {
            LogDeletedDuringProcessing(logger, document.Id);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Documento {DocumentId} ignorado (apagado ou já processado)")]
    private static partial void LogSkipped(ILogger logger, Guid documentId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Documento {DocumentId} processado: {Pages} páginas, tentativa {Attempt}")]
    private static partial void LogProcessed(ILogger logger, Guid documentId, int pages, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Documento {DocumentId} falhou: {Reason}")]
    private static partial void LogFailed(ILogger logger, Guid documentId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Página {Page} do documento {DocumentId} não pôde ser lida")]
    private static partial void LogPageFailed(ILogger logger, Exception exception, Guid documentId, int page);

    [LoggerMessage(Level = LogLevel.Information, Message = "Documento {DocumentId} foi apagado durante o processamento")]
    private static partial void LogDeletedDuringProcessing(ILogger logger, Guid documentId);
}

/// <summary>Problema do próprio arquivo: repetir não adianta.</summary>
public sealed class PermanentProcessingException(string message) : Exception(message);

public static class ProgressMessages
{
    public static DocumentProgressChanged ToProgressMessage(this Document d) => new(
        d.Id, d.OwnerId, d.Status.ToString(), d.Stage.ToString(), d.PagesProcessed, d.PageCount, d.ProgressPercent, d.FailureReason);
}

/// <summary>Esgotadas as tentativas, a mensagem vai para a fila de erro (process-document_error) e o documento fica como falha.</summary>
public sealed partial class ProcessDocumentFaultConsumer(IAppDbContext db, TimeProvider clock, ILogger<ProcessDocumentFaultConsumer> logger)
    : IConsumer<Fault<ProcessDocument>>
{
    public async Task Consume(ConsumeContext<Fault<ProcessDocument>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var id = context.Message.Message.DocumentId;
        LogExhausted(logger, id, context.Message.Exceptions.FirstOrDefault()?.Message ?? "?");
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == id, context.CancellationToken);
        if (document is null || document.Status == DocumentStatus.Ready)
        {
            return;
        }

        document.Fail("Não foi possível processar agora por um problema temporário. Tente reprocessar em alguns minutos.", clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(document.ToProgressMessage(), context.CancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Documento {DocumentId} esgotou as tentativas: {Error}")]
    private static partial void LogExhausted(ILogger logger, Guid documentId, string error);
}

/// <summary>Apaga o arquivo de um documento removido. Repetido automaticamente se o armazenamento falhar.</summary>
public sealed class DeleteStoredFileConsumer(IObjectStorage storage) : IConsumer<DeleteStoredFile>
{
    public Task Consume(ConsumeContext<DeleteStoredFile> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return storage.DeleteAsync(context.Message.StorageKey, context.CancellationToken);
    }
}

public sealed class ProcessDocumentConsumerDefinition : ConsumerDefinition<ProcessDocumentConsumer>
{
    public ProcessDocumentConsumerDefinition(IOptions<WorkerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConcurrentMessageLimit = options.Value.ConcurrentDocuments;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<ProcessDocumentConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseMessageRetry(r =>
        {
            r.Intervals(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2));
            r.Ignore<PermanentProcessingException>();
        });
    }
}

public sealed class DeleteStoredFileConsumerDefinition : ConsumerDefinition<DeleteStoredFileConsumer>
{
    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<DeleteStoredFileConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseMessageRetry(r => r.Exponential(5, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(5)));
    }
}
