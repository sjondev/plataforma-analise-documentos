using AnaliseDocumentos.Application.Documents;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Busca pelo conteúdo dos PDFs (texto das páginas, inclusive o obtido por OCR).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/search")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class SearchController(ContentSearch search) : ControllerBase
{
    /// <summary>
    /// Páginas encontradas, da mais relevante para a menos (até 50; truncated = há mais), com um trecho em volta e o
    /// motivo (match): frase exata, as palavras ou o mesmo sentido (sinônimos). documentId restringe a um documento.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<SearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SearchResponse>> Search([FromQuery] string q, [FromQuery] Guid? documentId, CancellationToken ct) =>
        Ok(await search.SearchAsync(q, documentId, ct));
}
