using AnaliseDocumentos.Application.Documents;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Progresso de leitura/escuta e marcadores de um documento.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/documents/{documentId:guid}")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class ReadingController(ReadingService reading) : ControllerBase
{
    /// <summary>Onde a pessoa parou (página 1 se nunca abriu).</summary>
    [HttpGet("progress")]
    [ProducesResponseType<ReadingProgressResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ReadingProgressResponse>> GetProgress(Guid documentId, CancellationToken ct) =>
        Ok(await reading.GetProgressAsync(documentId, ct));

    /// <summary>Salva a página atual (e a frase, quando ouvindo). Também marca o documento como aberto agora.</summary>
    [HttpPut("progress")]
    [ProducesResponseType<ReadingProgressResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ReadingProgressResponse>> SaveProgress(Guid documentId, ProgressRequest request, CancellationToken ct) =>
        Ok(await reading.SaveProgressAsync(documentId, request, ct));

    /// <summary>Marcadores do documento, por página.</summary>
    [HttpGet("bookmarks")]
    [ProducesResponseType<IReadOnlyList<BookmarkResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BookmarkResponse>>> Bookmarks(Guid documentId, CancellationToken ct) =>
        Ok(await reading.ListBookmarksAsync(documentId, ct));

    /// <summary>Cria um marcador numa página.</summary>
    [HttpPost("bookmarks")]
    [ProducesResponseType<BookmarkResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<BookmarkResponse>> AddBookmark(Guid documentId, BookmarkRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await reading.AddBookmarkAsync(documentId, request, ct));

    /// <summary>Remove um marcador.</summary>
    [HttpDelete("bookmarks/{bookmarkId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteBookmark(Guid documentId, Guid bookmarkId, CancellationToken ct)
    {
        await reading.DeleteBookmarkAsync(documentId, bookmarkId, ct);
        return NoContent();
    }
}
