using AnaliseDocumentos.Application.Documents;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Pastas da biblioteca (um nível de subpasta).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/folders")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class FoldersController(FolderService folders) : ControllerBase
{
    /// <summary>Pastas do usuário com a contagem de documentos.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<FolderResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FolderResponse>>> List(CancellationToken ct) => Ok(await folders.ListAsync(ct));

    /// <summary>Cria uma pasta (parentId opcional cria subpasta).</summary>
    [HttpPost]
    [ProducesResponseType<FolderResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FolderResponse>> Create(FolderRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await folders.CreateAsync(request, ct));

    /// <summary>Renomeia a pasta.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<FolderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FolderResponse>> Rename(Guid id, FolderRequest request, CancellationToken ct) =>
        Ok(await folders.RenameAsync(id, request, ct));

    /// <summary>Apaga a pasta e suas subpastas. Os documentos não são apagados: voltam para "Sem pasta".</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await folders.DeleteAsync(id, ct);
        return NoContent();
    }
}

/// <summary>Etiquetas do usuário.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/tags")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class TagsController(FolderService folders) : ControllerBase
{
    /// <summary>Etiquetas com a contagem de documentos.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<TagResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TagResponse>>> List(CancellationToken ct) => Ok(await folders.ListTagsAsync(ct));
}
