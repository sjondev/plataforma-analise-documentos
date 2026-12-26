using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Workers.Processing;

public static class InsightMessages
{
    public static DocumentInsightsChanged ToInsights(this Document d, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        var relevant = d.Pages.Where(p => p.VisualStatus != PageVisualStatus.NotNeeded).ToList();
        return new DocumentInsightsChanged(
            d.Id, d.OwnerId, d.IndexStatus.ToString(), d.VisualStatus.ToString(),
            relevant.Count(p => p.VisualStatus != PageVisualStatus.Pending), relevant.Count, message ?? d.VisualStatusReason);
    }
}

/// <summary>Monta o índice de busca (worker de PDF). Depois, encaminha a análise visual se houver páginas para isso.</summary>
public sealed partial class IndexDocumentConsumer(
    IAppDbContext db,
    DocumentIndexer indexer,
    IVectorIndex vectors,
    IOptions<Infrastructure.Ai.AiOptions> aiOptions,
    TimeProvider clock,
    ILogger<IndexDocumentConsumer> logger) : IConsumer<IndexDocument>
{
    public async Task Consume(ConsumeContext<IndexDocument> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var ct = context.CancellationToken;
        var document = await db.Documents.Include(d => d.Pages)
            .SingleOrDefaultAsync(d => d.Id == context.Message.DocumentId && d.OwnerId == context.Message.OwnerId, ct);
        if (document is null || document.Status != DocumentStatus.Ready)
        {
            return;
        }

        try
        {
            await IndexAsync(context, document, ct);
        }
        catch (DbUpdateException)
        {
            if (await db.Documents.AnyAsync(d => d.Id == document.Id, CancellationToken.None))
            {
                throw;
            }

            // O documento (ou a conta) foi apagado durante a indexação. O DeleteDocumentIndex pode ter rodado antes
            // de os vetores serem gravados: apaga de novo para não sobrar trecho de documento excluído na busca.
            LogDeletedDuringIndexing(logger, document.Id);
            await vectors.DeleteDocumentAsync(document.OwnerId, document.Id, CancellationToken.None);
        }
    }

    private async Task IndexAsync(ConsumeContext<IndexDocument> context, Document document, CancellationToken ct)
    {
        document.StartIndexing(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await context.Publish(document.ToInsights(), ct);

        var chunks = await indexer.IndexAllAsync(document.Id, document.OwnerId, ct);
        document.Indexed(chunks, clock.GetUtcNow());
        LogIndexed(logger, document.Id, chunks);

        var analyzeVisuals = false;
        if (document.Pages.Any(p => p.VisualStatus == PageVisualStatus.Pending))
        {
            if (aiOptions.Value.AutoAnalyzeVisuals)
            {
                document.StartVisualAnalysis(clock.GetUtcNow());
                analyzeVisuals = true;
            }
            else
            {
                foreach (var page in document.Pages.Where(p => p.VisualStatus == PageVisualStatus.Pending))
                {
                    page.VisualUnavailable("A análise visual automática está desligada. Peça a análise de gráficos e tabelas na tela do documento.");
                }

                document.FinishVisualAnalysis(clock.GetUtcNow());
            }
        }
        else
        {
            document.FinishVisualAnalysis(clock.GetUtcNow());
        }

        await db.SaveChangesAsync(ct);
        await context.Publish(document.ToInsights(), ct);

        // Publicado depois de salvar, para o worker de IA já encontrar a análise como "em andamento".
        if (analyzeVisuals)
        {
            await context.Publish(new AnalyzeDocumentVisuals(document.Id, document.OwnerId), ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Documento {DocumentId} indexado: {Chunks} trechos")]
    private static partial void LogIndexed(ILogger logger, Guid documentId, int chunks);

    [LoggerMessage(Level = LogLevel.Information, Message = "Documento {DocumentId} apagado durante a indexação; índice removido")]
    private static partial void LogDeletedDuringIndexing(ILogger logger, Guid documentId);
}

public sealed class IndexDocumentFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<IndexDocument>>
{
    public async Task Consume(ConsumeContext<Fault<IndexDocument>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var id = context.Message.Message.DocumentId;
        var document = await db.Documents.Include(d => d.Pages).SingleOrDefaultAsync(d => d.Id == id, context.CancellationToken);
        if (document is null)
        {
            return;
        }

        document.IndexFailed("Não foi possível preparar a busca deste documento agora (serviço de busca fora do ar). Tente reindexar em alguns minutos.", clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(document.ToInsights(), context.CancellationToken);
    }
}

/// <summary>Análise visual com IA (worker de IA). Ao terminar, indexa os elementos para o chat encontrá-los.</summary>
public sealed class AnalyzeDocumentVisualsConsumer(
    IAppDbContext db,
    VisualAnalyzer analyzer,
    DocumentIndexer indexer,
    IOptions<Infrastructure.Ai.AiOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions,
    TimeProvider clock) : IConsumer<AnalyzeDocumentVisuals>
{
    public async Task Consume(ConsumeContext<AnalyzeDocumentVisuals> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(workerOptions.Value.AiJobTimeout);
        var ct = timeout.Token;
        var message = context.Message;

        await analyzer.RunAsync(message.DocumentId, message.OwnerId, aiOptions.Value.MaxVisualPagesPerDocument,
            d => context.Publish(d.ToInsights(), ct), ct);

        var document = await db.Documents.Include(d => d.Pages).SingleOrDefaultAsync(d => d.Id == message.DocumentId && d.OwnerId == message.OwnerId, ct);
        if (document is null || document.IndexStatus != IndexStatus.Indexed)
        {
            return;
        }

        var chunks = await indexer.ReindexElementsAsync(document.Id, document.OwnerId, ct);
        document.Indexed(chunks, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await context.Publish(document.ToInsights(), ct);
    }
}

public sealed class AnalyzeDocumentVisualsFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<AnalyzeDocumentVisuals>>
{
    public async Task Consume(ConsumeContext<Fault<AnalyzeDocumentVisuals>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var id = context.Message.Message.DocumentId;
        var document = await db.Documents.Include(d => d.Pages).SingleOrDefaultAsync(d => d.Id == id, context.CancellationToken);
        if (document is null)
        {
            return;
        }

        foreach (var page in document.Pages.Where(p => p.VisualStatus == PageVisualStatus.Pending))
        {
            page.VisualFailed("O serviço de IA não respondeu. Peça a análise de novo em alguns minutos.");
        }

        document.FinishVisualAnalysis(clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(document.ToInsights(), context.CancellationToken);
    }
}

/// <summary>Executa um modo de análise (worker de IA), avisando o andamento pelo SignalR.</summary>
public sealed class RunDocumentAnalysisConsumer(AnalysisRunner runner, IOptions<WorkerOptions> workerOptions) : IConsumer<RunDocumentAnalysis>
{
    public async Task Consume(ConsumeContext<RunDocumentAnalysis> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(workerOptions.Value.AiJobTimeout);
        await runner.RunAsync(context.Message.AnalysisId, context.Message.OwnerId,
            (a, percent, step) => context.Publish(new AnalysisProgressChanged(a.Id, a.DocumentId, a.OwnerId, a.Status.ToString(), percent, step), timeout.Token),
            timeout.Token);
    }
}

public sealed class RunDocumentAnalysisFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<RunDocumentAnalysis>>
{
    public async Task Consume(ConsumeContext<Fault<RunDocumentAnalysis>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var analysis = await db.DocumentAnalyses.SingleOrDefaultAsync(a => a.Id == context.Message.Message.AnalysisId, context.CancellationToken);
        if (analysis is null || analysis.Status == AnalysisStatus.Done)
        {
            return;
        }

        analysis.Fail("O serviço de IA não respondeu. Tente de novo em alguns minutos.", clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(new AnalysisProgressChanged(analysis.Id, analysis.DocumentId, analysis.OwnerId, analysis.Status.ToString(), 100, "Falhou"), context.CancellationToken);
    }
}

/// <summary>Gera flashcards ou um questionário (worker de IA), avisando o andamento pelo SignalR.</summary>
public sealed class RunStudyGenerationConsumer(AnaliseDocumentos.Application.Study.StudyGenerator generator, IOptions<WorkerOptions> workerOptions)
    : IConsumer<AnaliseDocumentos.Application.Study.RunStudyGeneration>
{
    public async Task Consume(ConsumeContext<AnaliseDocumentos.Application.Study.RunStudyGeneration> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(workerOptions.Value.AiJobTimeout);
        await generator.RunAsync(context.Message.GenerationId, context.Message.OwnerId,
            (g, percent, step) => context.Publish(
                new AnaliseDocumentos.Application.Study.StudyJobChanged(g.Id, g.Kind.ToString(), g.DocumentId, g.OwnerId, g.Status.ToString(), percent, step), timeout.Token),
            timeout.Token);
    }
}

public sealed class RunStudyGenerationFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<AnaliseDocumentos.Application.Study.RunStudyGeneration>>
{
    public async Task Consume(ConsumeContext<Fault<AnaliseDocumentos.Application.Study.RunStudyGeneration>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var generation = await db.StudyGenerations.SingleOrDefaultAsync(g => g.Id == context.Message.Message.GenerationId, context.CancellationToken);
        if (generation is null || generation.Status is AnalysisStatus.Done or AnalysisStatus.Failed)
        {
            return;
        }

        generation.Fail("O serviço de IA não respondeu. Tente de novo em alguns minutos.", clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(
            new AnaliseDocumentos.Application.Study.StudyJobChanged(generation.Id, generation.Kind.ToString(), generation.DocumentId, generation.OwnerId, generation.Status.ToString(), 100, "Falhou"),
            context.CancellationToken);
    }
}

/// <summary>Compara documentos (worker de IA), avisando o andamento pelo SignalR.</summary>
public sealed class RunComparisonConsumer(AnaliseDocumentos.Application.Study.ComparisonRunner runner, IOptions<WorkerOptions> workerOptions)
    : IConsumer<AnaliseDocumentos.Application.Study.RunComparison>
{
    public async Task Consume(ConsumeContext<AnaliseDocumentos.Application.Study.RunComparison> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(workerOptions.Value.AiJobTimeout);
        await runner.RunAsync(context.Message.ComparisonId, context.Message.OwnerId,
            (c, percent, step) => context.Publish(
                new AnaliseDocumentos.Application.Study.StudyJobChanged(c.Id, "Comparison", null, c.OwnerId, c.Status.ToString(), percent, step), timeout.Token),
            timeout.Token);
    }
}

public sealed class RunComparisonFaultConsumer(IAppDbContext db, TimeProvider clock) : IConsumer<Fault<AnaliseDocumentos.Application.Study.RunComparison>>
{
    public async Task Consume(ConsumeContext<Fault<AnaliseDocumentos.Application.Study.RunComparison>> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var comparison = await db.Comparisons.SingleOrDefaultAsync(c => c.Id == context.Message.Message.ComparisonId, context.CancellationToken);
        if (comparison is null || comparison.Status is AnalysisStatus.Done or AnalysisStatus.Failed)
        {
            return;
        }

        comparison.Fail("O serviço de IA não respondeu. Tente de novo em alguns minutos.", clock.GetUtcNow());
        await db.SaveChangesAsync(context.CancellationToken);
        await context.Publish(
            new AnaliseDocumentos.Application.Study.StudyJobChanged(comparison.Id, "Comparison", null, comparison.OwnerId, comparison.Status.ToString(), 100, "Falhou"),
            context.CancellationToken);
    }
}

/// <summary>Remove os vetores de um documento apagado (repetido se o Qdrant estiver fora do ar).</summary>
public sealed class DeleteDocumentIndexConsumer(IVectorIndex index) : IConsumer<DeleteDocumentIndex>
{
    public Task Consume(ConsumeContext<DeleteDocumentIndex> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return index.DeleteDocumentAsync(context.Message.OwnerId, context.Message.DocumentId, context.CancellationToken);
    }
}

/// <summary>Repetições com espera crescente; erro do provedor de IA conta como temporário.</summary>
public sealed class AiJobDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    public AiJobDefinition(IOptions<WorkerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConcurrentMessageLimit = options.Value.ConcurrentAiJobs;
    }

    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpointConfigurator, IConsumerConfigurator<TConsumer> consumerConfigurator, IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseMessageRetry(r =>
        {
            r.Intervals(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
            r.Ignore<AiRefusedException>();
            r.Ignore<AiInvalidOutputException>();
        });
    }
}

public sealed class IndexJobDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    public IndexJobDefinition(IOptions<WorkerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ConcurrentMessageLimit = options.Value.ConcurrentDocuments;
    }

    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpointConfigurator, IConsumerConfigurator<TConsumer> consumerConfigurator, IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseMessageRetry(r => r.Intervals(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)));
    }
}
