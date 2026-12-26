using AnaliseDocumentos.Application.Study;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Destaques e anotações do leitor, presos a um trecho (retângulos relativos à página) ou à página inteira.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/documents/{documentId:guid}/highlights")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class HighlightsController(HighlightService highlights) : ControllerBase
{
    /// <summary>Destaques do documento (opcionalmente de uma página), em ordem de página.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<HighlightResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<HighlightResponse>>> List(Guid documentId, [FromQuery] int? page, CancellationToken ct) =>
        Ok(await highlights.ListAsync(documentId, page, ct));

    /// <summary>Cria um destaque (rects + quote) ou uma anotação de página (só note). Cores: yellow, green, blue, pink.</summary>
    [HttpPost]
    [ProducesResponseType<HighlightResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<HighlightResponse>> Create(Guid documentId, CreateHighlightRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await highlights.CreateAsync(documentId, request, ct));

    /// <summary>Muda a cor ou a anotação.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<HighlightResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<HighlightResponse>> Update(Guid documentId, Guid id, UpdateHighlightRequest request, CancellationToken ct) =>
        Ok(await highlights.UpdateAsync(documentId, id, request, ct));

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid documentId, Guid id, CancellationToken ct)
    {
        await highlights.DeleteAsync(documentId, id, ct);
        return NoContent();
    }
}
