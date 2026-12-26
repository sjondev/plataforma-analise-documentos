using System.Diagnostics;
using AnaliseDocumentos.Application.Common.Observability;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Storage;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Workers.Pdf;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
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
    IOptions<OcrOptions> ocrOptions,
    TesseractOcr ocr,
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

        using var activity = Telemetry.Source.StartActivity("Processar documento");
        activity?.SetTag("documento.id", document.Id);
        var started = Stopwatch.GetTimestamp();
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
            document.StartIndexing(clock.GetUtcNow());
            await SaveAndReportAsync(context, document, force: true, ct);

            RecordProcessed(document, "pronto", started);
            activity?.SetTag("documento.paginas", document.PageCount);

            // Só depois de salvar: o worker de índice precisa ver o documento já pronto (o worker não usa outbox).
            await context.Publish(new IndexDocument(document.Id, document.OwnerId), ct);
            LogProcessed(logger, document.Id, document.PageCount ?? 0, document.ProcessingAttempts);
        }
        catch (PermanentProcessingException e)
        {
            await FailAsync(context, document, e.Message);
            RecordProcessed(document, "falha", started);
            activity?.SetStatus(ActivityStatusCode.Error, e.Message);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !context.CancellationToken.IsCancellationRequested)
        {
            await FailAsync(context, document, "O processamento demorou mais que o permitido. O arquivo pode ser grande ou complexo demais.");
            RecordProcessed(document, "falha", started);
            activity?.SetStatus(ActivityStatusCode.Error, "timeout");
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

            // 1. Texto, estrutura e indícios visuais de cada página.
            foreach (var page in document.Pages.Where(p => p.Status == PageStatus.Pending).OrderBy(p => p.Number).ToList())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var pdfPage = pdf.GetPage(page.Number);
                    var content = PageAnalyzer.Analyze(pdfPage);
                    page.SetText(content.Text, content.Blocks.Count > 0 ? PageBlocks.Serialize(content.Blocks) : null);
                    var scanned = page.Status == PageStatus.NoText && content.ImageCount > 0;
                    page.SetVisuals(content.ImageCount, content.VectorPathCount,
                        PageAnalyzer.NeedsVisualAnalysis(content.ImageCount, content.VectorPathCount, content.ImageAreaRatio, scanned));
                }
                catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
                {
                    LogPageFailed(logger, e, document.Id, page.Number);
                    page.SetFailed("Não foi possível ler esta página do PDF.");
                }

                document.PageCompleted(clock.GetUtcNow());
                await SaveAndReportAsync(context, document, force: false, ct);
            }

            // 2. OCR das páginas sem texto selecionável; imagens das páginas que terão análise visual.
            var sizes = document.Pages.ToDictionary(p => p.Number, p => SafeSize(pdf, p.Number));
            var needOcr = document.Pages.Where(p => p.Status == PageStatus.NoText && p.OcrConfidence is null).OrderBy(p => p.Number).ToList();
            if (needOcr.Count > 0)
            {
                document.BeginOcr(clock.GetUtcNow());
                await SaveAndReportAsync(context, document, force: true, ct);
                foreach (var page in needOcr)
                {
                    await OcrPageAsync(document, page, path, sizes[page.Number], ct);
                    await SaveAndReportAsync(context, document, force: false, ct);
                }
            }

            foreach (var page in document.Pages.Where(p => p.VisualStatus == PageVisualStatus.Pending).OrderBy(p => p.Number))
            {
                await StorePageImageAsync(document, page, path, sizes[page.Number], ct);
            }
        }
    }

    private async Task OcrPageAsync(Document document, DocumentPage page, string path, (double W, double H) size, CancellationToken ct)
    {
        if (!CanRender)
        {
            page.SetOcrUnavailable("Esta página não tem texto selecionável e o reconhecimento de texto (OCR) não está disponível neste servidor.");
            return;
        }

        try
        {
            var png = await PageRenderer.RenderPngAsync(path, page.Number, size.W, size.H, ocrOptions.Value.Dpi, ct);
            var result = await ocr.RecognizeAsync(png, ct);
            page.SetOcrText(result.Text, result.Confidence, result.Blocks.Count > 0 ? PageBlocks.Serialize(result.Blocks) : null, result.Lines.Count > 0 ? OcrLayout.Serialize(result.Lines) : null);
        }
        catch (OcrUnavailableException e)
        {
            LogOcrUnavailable(logger, e, document.Id);
            page.SetOcrUnavailable($"Esta página não tem texto selecionável e não foi possível reconhecer o texto: {e.Message}");
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException)
        {
            LogPageFailed(logger, e, document.Id, page.Number);
            page.SetOcrText(string.Empty, 0);
            page.SetOcrUnavailable("O reconhecimento de texto (OCR) desta página falhou. A página pode estar danificada ou ser complexa demais.");
        }
    }

    private async Task StorePageImageAsync(Document document, DocumentPage page, string path, (double W, double H) size, CancellationToken ct)
    {
        if (!CanRender)
        {
            page.VisualUnavailable("Não foi possível gerar a imagem desta página neste servidor.");
            return;
        }

        try
        {
            var longest = Math.Max(size.W, size.H);
            var dpi = Math.Min(workerOptions.Value.VisualDpi, (int)(1600 * 72 / Math.Max(1, longest)));
            var png = await PageRenderer.RenderPngAsync(path, page.Number, size.W, size.H, Math.Max(50, dpi), ct);
            await using var stream = new MemoryStream(png);
            await storage.PutAsync(PageImages.Key(document.StorageKey, page.Number), stream, "image/png", ct);
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException and not IOException)
        {
            LogPageFailed(logger, e, document.Id, page.Number);
            page.VisualFailed("Não foi possível gerar a imagem desta página para a análise visual.");
        }
    }

    private static (double W, double H) SafeSize(PdfDocument pdf, int number)
    {
        try
        {
            var page = pdf.GetPage(number);
            return (page.Width, page.Height);
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            return (595, 842); // A4
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatformGuard("linux")]
    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    [System.Runtime.Versioning.SupportedOSPlatformGuard("macos")]
    private static bool CanRender => OperatingSystem.IsLinux() || OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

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

    private static void RecordProcessed(Document document, string result, long started)
    {
        var resultTag = new KeyValuePair<string, object?>("resultado", result);
        Telemetry.DocumentsProcessed.Add(1, resultTag);
        Telemetry.ProcessingDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, resultTag);
        foreach (var group in document.Pages.GroupBy(PageOrigin))
        {
            Telemetry.PagesProcessed.Add(group.Count(), new KeyValuePair<string, object?>("origem", group.Key));
        }
    }

    private static string PageOrigin(DocumentPage page) => page.TextSource switch
    {
        TextSource.TextLayer => "texto",
        TextSource.None => "sem_texto",
        _ => "ocr",
    };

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "OCR indisponível para o documento {DocumentId}")]
    private static partial void LogOcrUnavailable(ILogger logger, Exception exception, Guid documentId);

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
        return DeleteAllAsync(context.Message.StorageKey, context.CancellationToken);
    }

    private async Task DeleteAllAsync(string key, CancellationToken ct)
    {
        await storage.DeleteAsync(key, ct);
        await storage.DeletePrefixAsync(PageImages.Prefix(key), ct);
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
