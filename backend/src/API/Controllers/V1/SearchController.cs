using AnaliseDocumentos.Application.Documents;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Busca pelo conteúdo dos PDFs (texto das páginas, inclusive o obtido por OCR).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/search")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class SearchController(LibraryService library) : ControllerBase
{
    /// <summary>
    /// Páginas onde o termo aparece, com um trecho em volta (até 50; truncated = há mais). documentId restringe a um documento.
    /// Busca literal (não semântica): para perguntas em linguagem natural use o chat.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<SearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SearchResponse>> Search([FromQuery] string q, [FromQuery] Guid? documentId, CancellationToken ct) =>
        Ok(await library.SearchContentAsync(q, documentId, ct));
}
