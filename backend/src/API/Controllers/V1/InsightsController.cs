using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Analysis;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Cobertura do processamento, elementos visuais interpretados e modos de análise de um documento.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/documents/{documentId:guid}")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class InsightsController(InsightsService insights, AnaliseDocumentos.Application.Export.ExportService export) : ControllerBase
{
    /// <summary>Relatório de cobertura: situação de cada página (texto, OCR, análise visual) e o motivo de qualquer limitação.</summary>
    [HttpGet("coverage")]
    [ProducesResponseType<CoverageReport>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CoverageReport>> Coverage(Guid documentId, CancellationToken ct) =>
        Ok(await insights.GetCoverageAsync(documentId, ct));

    /// <summary>Gráficos, tabelas, diagramas, fórmulas e anotações interpretados (opcionalmente de uma página).</summary>
    [HttpGet("elements")]
    [ProducesResponseType<IReadOnlyList<ElementResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ElementResponse>>> Elements(Guid documentId, [FromQuery] int? page, CancellationToken ct) =>
        Ok(await insights.GetElementsAsync(documentId, page, ct));

    /// <summary>Pede de novo a análise visual das páginas que ficaram sem análise (falha, IA desligada, cota).</summary>
    [HttpPost("elements/reanalyze")]
    [EnableRateLimiting(HttpSecuritySetup.AiRateLimit)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Reanalyze(Guid documentId, CancellationToken ct)
    {
        await insights.ReanalyzeVisualsAsync(documentId, ct);
        return Accepted();
    }

    /// <summary>Prepara de novo o índice de busca do chat (documentos antigos ou depois de falha).</summary>
    [HttpPost("index")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reindex(Guid documentId, CancellationToken ct)
    {
        await insights.ReindexAsync(documentId, ct);
        return Accepted();
    }

    /// <summary>Histórico de análises do documento.</summary>
    [HttpGet("analyses")]
    [ProducesResponseType<IReadOnlyList<AnalysisResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AnalysisResponse>>> Analyses(Guid documentId, CancellationToken ct) =>
        Ok(await insights.ListAnalysesAsync(documentId, ct));

    /// <summary>
    /// Pede uma análise: Quick (resumo rápido), Detailed, Executive, Technical, Critical, Custom (com instruction) ou Study
    /// (material de estudo: explicações, exemplos, glossário e revisão; instruction opcional = assunto).
    /// Roda em segundo plano; o andamento chega pelo SignalR (analysisProgress).
    /// </summary>
    [HttpPost("analyses")]
    [EnableRateLimiting(HttpSecuritySetup.AiRateLimit)]
    [ProducesResponseType<AnalysisResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AnalysisResponse>> RequestAnalysis(Guid documentId, CreateAnalysisRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await insights.RequestAnalysisAsync(documentId, request, ct));

    /// <summary>Uma análise com o resultado em Markdown (referências de página no formato [p. N]).</summary>
    [HttpGet("analyses/{analysisId:guid}")]
    [ProducesResponseType<AnalysisResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AnalysisResponse>> GetAnalysis(Guid documentId, Guid analysisId, CancellationToken ct) =>
        Ok(await insights.GetAnalysisAsync(documentId, analysisId, ct));

    /// <summary>Baixa a análise em Markdown (format=md) ou PDF (format=pdf), com documento, modelo e versão do prompt.</summary>
    [HttpGet("analyses/{analysisId:guid}/export")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/markdown", "application/pdf")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ExportAnalysis(
        Guid documentId,
        Guid analysisId,
        [FromQuery] AnaliseDocumentos.Application.Export.ExportFormat format = AnaliseDocumentos.Application.Export.ExportFormat.Md,
        CancellationToken ct = default)
    {
        var file = await export.ExportAnalysisAsync(documentId, analysisId, format, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Apaga uma análise do histórico.</summary>
    [HttpDelete("analyses/{analysisId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteAnalysis(Guid documentId, Guid analysisId, CancellationToken ct)
    {
        await insights.DeleteAnalysisAsync(documentId, analysisId, ct);
        return NoContent();
    }
}

/// <summary>Situação da IA para a interface: configurada ou não, provedor, modelo e uso do mês.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/ai")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class AiController(InsightsService insights) : ControllerBase
{
    /// <summary>Se a IA está configurada (e por que não), provedor, modelo e quanto o usuário gastou da cota do mês.</summary>
    [HttpGet("status")]
    [ProducesResponseType<AiStatusResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AiStatusResponse>> Status(CancellationToken ct) => Ok(await insights.GetAiStatusAsync(ct));
}
