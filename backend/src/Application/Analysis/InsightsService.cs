using System.Text.Json;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>Relatório de cobertura, elementos visuais interpretados, análises e situação da IA.</summary>
public sealed class InsightsService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IAiGateway ai,
    IMessagePublisher publisher,
    IAiBudget budget,
    TimeProvider clock)
{
    public async Task<CoverageReport> GetCoverageAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();
        var pages = await db.DocumentPages.AsNoTracking().Where(p => p.DocumentId == documentId).OrderBy(p => p.Number)
            .Select(p => new { p.Number, p.Status, p.TextSource, p.WordCount, p.OcrConfidence, p.Limitation, p.VisualStatus, p.VisualLimitation })
            .ToListAsync(ct);
        var elements = (await db.PageElements.AsNoTracking().Where(e => e.DocumentId == documentId)
                .Select(e => new { e.PageNumber, e.Kind, e.Title }).ToListAsync(ct))
            .ToLookup(e => e.PageNumber);

        var coverage = pages.Select(p => new PageCoverage(
            p.Number,
            p.Status.ToString(),
            p.TextSource.ToString(),
            p.WordCount,
            p.OcrConfidence,
            p.Limitation,
            p.VisualStatus.ToString(),
            p.VisualLimitation,
            elements[p.Number].Select(e => e.Title is null ? ElementText.Label(e.Kind) : $"{ElementText.Label(e.Kind)}: {e.Title}").ToList())).ToList();

        return new CoverageReport(
            documentId,
            document.PageCount ?? 0,
            pages.Count(p => p.Status == PageStatus.Done),
            pages.Count(p => p.TextSource == TextSource.Ocr),
            pages.Count(p => p.Status == PageStatus.NoText),
            pages.Count(p => p.Status == PageStatus.Failed),
            pages.Count(p => p.VisualStatus != PageVisualStatus.NotNeeded),
            pages.Count(p => p.VisualStatus == PageVisualStatus.Done),
            pages.Count(p => p.VisualStatus is PageVisualStatus.Failed or PageVisualStatus.Unavailable or PageVisualStatus.Pending),
            coverage.Sum(c => c.Elements.Count),
            document.IndexStatus.ToString(),
            document.ChunkCount,
            document.VisualStatus.ToString(),
            document.VisualStatusReason,
            coverage);
    }

    public async Task<IReadOnlyList<ElementResponse>> GetElementsAsync(Guid documentId, int? page, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureOwnedAsync(documentId, ownerId, ct);
        var query = db.PageElements.AsNoTracking().Where(e => e.DocumentId == documentId && e.OwnerId == ownerId);
        if (page is not null)
        {
            query = query.Where(e => e.PageNumber == page);
        }

        var rows = await query.OrderBy(e => e.PageNumber).ThenBy(e => e.Ordinal).Take(500).ToListAsync(ct);
        return rows.Select(e =>
        {
            VisualElement? data = null;
            try
            {
                data = JsonSerializer.Deserialize<VisualElement>(e.DataJson, VisualData.Json);
            }
            catch (JsonException)
            {
                // Dado antigo ou inválido: mostra só a explicação.
            }

            return new ElementResponse(
                e.Id, e.PageNumber, e.Kind, e.Title, e.Explanation,
                data?.Facts ?? [], data?.Interpretation ?? [], e.HasApproximateValues, e.ContinuesFromPreviousPage,
                data?.Table, data?.Chart, data?.Formula, e.Model, e.PromptVersion);
        }).ToList();
    }

    /// <summary>Refaz a análise visual das páginas que ficaram sem análise (ex.: depois de configurar a IA).</summary>
    public async Task ReanalyzeVisualsAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();
        if (document.Status != DocumentStatus.Ready)
        {
            throw new ConflictException("O documento ainda está sendo processado.");
        }

        if (document.VisualStatus == VisualAnalysisStatus.Running)
        {
            throw new ConflictException("A análise visual já está em andamento.");
        }

        if (!ai.Status.Configured)
        {
            throw AiErrors.NotConfigured();
        }

        document.StartVisualAnalysis(clock.GetUtcNow());
        await publisher.PublishAsync(new AnalyzeDocumentVisuals(document.Id, ownerId), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Prepara (ou refaz) o índice de busca, ex.: documentos enviados antes desta versão ou após falha.</summary>
    public async Task ReindexAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();
        if (document.Status != DocumentStatus.Ready)
        {
            throw new ConflictException("O documento ainda está sendo processado.");
        }

        if (document.IndexStatus == IndexStatus.Indexing)
        {
            throw new ConflictException("A busca deste documento já está sendo preparada.");
        }

        document.StartIndexing(clock.GetUtcNow());
        await publisher.PublishAsync(new IndexDocument(document.Id, ownerId), ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<AiStatusResponse> GetAiStatusAsync(CancellationToken ct)
    {
        var status = ai.Status;
        return new AiStatusResponse(status.Configured, status.Provider, status.Model, status.Reason, await budget.SummaryAsync(currentUser.RequiredId, ct));
    }

    public async Task<AnalysisResponse> RequestAnalysisAsync(Guid documentId, CreateAnalysisRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();
        if (document.Status != DocumentStatus.Ready)
        {
            throw new ConflictException("O documento ainda está sendo processado.");
        }

        if (!ai.Status.Configured)
        {
            throw AiErrors.NotConfigured();
        }

        if (request.Mode == AnalysisMode.Custom && string.IsNullOrWhiteSpace(request.Instruction))
        {
            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["instruction"] = ["Escreva o que você quer entender no documento."],
            });
        }

        await budget.EnsureAvailableAsync(ownerId, ct);
        var running = await db.DocumentAnalyses.AnyAsync(a => a.DocumentId == documentId && a.Mode == request.Mode
            && a.Instruction == (request.Mode == AnalysisMode.Custom || (request.Mode == AnalysisMode.Study && !string.IsNullOrWhiteSpace(request.Instruction)) ? request.Instruction!.Trim() : null)
            && (a.Status == AnalysisStatus.Queued || a.Status == AnalysisStatus.Running), ct);
        if (running)
        {
            throw new ConflictException("Essa análise já está sendo feita. Aguarde terminar.");
        }

        var analysis = new DocumentAnalysis(documentId, ownerId, request.Mode, request.Instruction, clock.GetUtcNow());
        db.DocumentAnalyses.Add(analysis);
        await publisher.PublishAsync(new RunDocumentAnalysis(analysis.Id, ownerId), ct);
        await db.SaveChangesAsync(ct);
        return ToResponse(analysis);
    }

    public async Task<IReadOnlyList<AnalysisResponse>> ListAnalysesAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureOwnedAsync(documentId, ownerId, ct);
        var rows = await db.DocumentAnalyses.AsNoTracking().Where(a => a.DocumentId == documentId && a.OwnerId == ownerId)
            .OrderByDescending(a => a.CreatedAt).Take(100).ToListAsync(ct);
        return rows.Select(ToResponse).ToList();
    }

    public async Task<AnalysisResponse> GetAnalysisAsync(Guid documentId, Guid analysisId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var analysis = await db.DocumentAnalyses.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == analysisId && a.DocumentId == documentId && a.OwnerId == ownerId, ct)
            ?? throw new NotFoundException("Análise não encontrada.");
        return ToResponse(analysis);
    }

    public async Task DeleteAnalysisAsync(Guid documentId, Guid analysisId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var deleted = await db.DocumentAnalyses.Where(a => a.Id == analysisId && a.DocumentId == documentId && a.OwnerId == ownerId).ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            throw new NotFoundException("Análise não encontrada.");
        }
    }

    private async Task EnsureOwnedAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.NotFound();
        }
    }

    private static AnalysisResponse ToResponse(DocumentAnalysis a) => new(
        a.Id, a.DocumentId, a.Mode, a.Instruction, a.Status, a.Result, a.FailureReason, a.Model, a.PromptVersion, a.FromCache, a.CreatedAt, a.CompletedAt);
}

/// <summary>Consulta e aplica a cota mensal de IA do usuário.</summary>
public interface IAiBudget
{
    Task<AiUsageSummary> SummaryAsync(Guid userId, CancellationToken ct);

    /// <summary>Lança 429 se o limite do mês já foi atingido.</summary>
    Task EnsureAvailableAsync(Guid userId, CancellationToken ct);
}
