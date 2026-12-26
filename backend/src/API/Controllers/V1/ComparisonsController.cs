using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Export;
using AnaliseDocumentos.Application.Study;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Comparação de 2 a 5 documentos: diferenças, pontos em comum e contradições, com referências [D1 p. 3].</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/comparisons")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class ComparisonsController(ComparisonService comparisons, ExportService export) : ControllerBase
{
    /// <summary>Comparações do usuário, mais recentes primeiro (sem o texto do resultado).</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ComparisonResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ComparisonResponse>>> List(CancellationToken ct) => Ok(await comparisons.ListAsync(ct));

    /// <summary>Pede uma comparação. Roda em segundo plano; o andamento chega pelo SignalR (studyProgress, kind=Comparison).</summary>
    [HttpPost]
    [EnableRateLimiting(HttpSecuritySetup.AiRateLimit)]
    [ProducesResponseType<ComparisonResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ComparisonResponse>> Create(CreateComparisonRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await comparisons.CreateAsync(request, ct));

    /// <summary>Uma comparação com o resultado em Markdown.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ComparisonResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ComparisonResponse>> Get(Guid id, CancellationToken ct) => Ok(await comparisons.GetAsync(id, ct));

    /// <summary>Baixa a comparação em Markdown (format=md) ou PDF (format=pdf).</summary>
    [HttpGet("{id:guid}/export")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/markdown", "application/pdf")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Export(Guid id, [FromQuery] ExportFormat format = ExportFormat.Md, CancellationToken ct = default)
    {
        var file = await export.ExportComparisonAsync(id, format, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await comparisons.DeleteAsync(id, ct);
        return NoContent();
    }
}
