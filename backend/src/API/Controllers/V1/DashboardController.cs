using AnaliseDocumentos.Application.Dashboard;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Painel inicial e histórico de estudo e análise.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class DashboardController(DashboardService dashboard, HistoryService history) : ControllerBase
{
    /// <summary>
    /// Totais da biblioteca por situação, favoritos, armazenamento usado, progresso de leitura, estudo (flashcards,
    /// questionários, destaques), uso de IA no mês e atividade recente.
    /// </summary>
    [HttpGet("dashboard")]
    [ProducesResponseType<DashboardResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DashboardResponse>> Get(CancellationToken ct) => Ok(await dashboard.GetAsync(ct));

    /// <summary>Histórico (leitura, análises, conversas, flashcards, questionários, comparações, destaques), mais recente primeiro. Para paginar, envie before = nextBefore.</summary>
    [HttpGet("history")]
    [ProducesResponseType<HistoryResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<HistoryResponse>> History([FromQuery] int limit = 30, [FromQuery] DateTimeOffset? before = null, CancellationToken ct = default) =>
        Ok(await history.ListAsync(limit, before, ct));
}
