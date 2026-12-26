using System.Globalization;
using AnaliseDocumentos.Api.Uploads;
using AnaliseDocumentos.Application.Documents;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>
/// Documentos do usuário logado. Todas as rotas exigem sessão; documento de outra pessoa responde 404.
/// Rotas que alteram dados exigem o cabeçalho X-XSRF-TOKEN.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/documents")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class DocumentsController(LibraryService library) : ControllerBase
{
    /// <summary>Envia um PDF (multipart/form-data, campo "file").</summary>
    /// <remarks>
    /// Valida tamanho (Documents:MaxFileSizeBytes, padrão 100 MB), assinatura %PDF, passa no antivírus e enfileira
    /// o processamento. Mesmo arquivo já enviado → 409 com code "duplicate" e existingDocumentId;
    /// use allowDuplicate=true para guardar mesmo assim.
    /// </remarks>
    [HttpPost]
    [UploadLimit]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DocumentResponse>> Upload(
        [FromForm] UploadDocumentForm form,
        [FromServices] DocumentUploadService uploads,
        [FromQuery] bool allowDuplicate,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (form.File is null)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["file"] = ["Escolha um arquivo PDF."],
            }));
        }

        // Copia para um arquivo temporário privado, apagado ao fechar: o processamento nunca roda sobre o corpo da requisição.
        var tempPath = Path.Combine(Path.GetTempPath(), $"upload-{Guid.NewGuid():N}.tmp");
        await using var temp = new FileStream(
            tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await using (var source = form.File.OpenReadStream())
        {
            await source.CopyToAsync(temp, ct);
        }

        var document = await uploads.UploadAsync(temp, form.File.FileName, form.FolderId, allowDuplicate, ct);
        return CreatedAtAction(nameof(Get), new { id = document.Id, version = "1" }, document);
    }

    /// <summary>Lista a biblioteca com busca, filtros, ordenação e paginação.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResponse<DocumentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<DocumentResponse>>> List([FromQuery] DocumentQuery query, CancellationToken ct) =>
        Ok(await library.ListAsync(query, ct));

    /// <summary>Documentos abertos recentemente, do mais recente para o mais antigo.</summary>
    [HttpGet("recent")]
    [ProducesResponseType<IReadOnlyList<DocumentResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DocumentResponse>>> Recent([FromQuery] int take = 5, CancellationToken ct = default) =>
        Ok(await library.RecentAsync(take, ct));

    /// <summary>Detalhes e situação do processamento de um documento.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> Get(Guid id, CancellationToken ct) => Ok(await library.GetAsync(id, ct));

    /// <summary>Renomeia o documento.</summary>
    [HttpPut("{id:guid}/title")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> Rename(Guid id, RenameRequest request, CancellationToken ct) =>
        Ok(await library.RenameAsync(id, request, ct));

    /// <summary>Move para uma pasta (folderId nulo = "Sem pasta").</summary>
    [HttpPut("{id:guid}/folder")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> Move(Guid id, MoveRequest request, CancellationToken ct) =>
        Ok(await library.MoveAsync(id, request, ct));

    /// <summary>Define a categoria do documento (categoryId nulo = sem categoria).</summary>
    [HttpPut("{id:guid}/category")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> SetCategory(Guid id, CategoryAssignRequest request, CancellationToken ct) =>
        Ok(await library.SetCategoryAsync(id, request, ct));

    /// <summary>Marca ou desmarca como favorito.</summary>
    [HttpPut("{id:guid}/favorite")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> Favorite(Guid id, FavoriteRequest request, CancellationToken ct) =>
        Ok(await library.SetFavoriteAsync(id, request, ct));

    /// <summary>Substitui as etiquetas do documento (cria as que ainda não existem).</summary>
    [HttpPut("{id:guid}/tags")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> Tags(Guid id, TagsRequest request, CancellationToken ct) =>
        Ok(await library.SetTagsAsync(id, request, ct));

    /// <summary>Exclui o documento, o texto extraído, marcadores e o arquivo guardado.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await library.DeleteAsync(id, ct);
        return NoContent();
    }

    /// <summary>Tenta processar de novo um documento com falha.</summary>
    [HttpPost("{id:guid}/reprocess")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DocumentResponse>> Reprocess(Guid id, CancellationToken ct) =>
        Accepted(await library.ReprocessAsync(id, ct));

    /// <summary>Texto extraído das páginas (até 50 por chamada), usado pelo "Ouvir" e pela busca.</summary>
    [HttpGet("{id:guid}/pages")]
    [ProducesResponseType<IReadOnlyList<PageResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PageResponse>>> Pages(Guid id, [FromQuery] int from = 1, [FromQuery] int to = 50, CancellationToken ct = default) =>
        Ok(await library.GetPagesAsync(id, from, to, ct));

    /// <summary>
    /// Posição das palavras de uma página digitalizada (OCR), para a camada de texto invisível do leitor: assim dá para
    /// selecionar, copiar e destacar trechos. Vazia quando a página tem texto próprio ou foi processada antes da fase 7.
    /// </summary>
    [HttpGet("{id:guid}/pages/{page:int}/ocr-layout")]
    [ProducesResponseType<OcrLayoutResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OcrLayoutResponse>> OcrLayout(Guid id, int page, CancellationToken ct) =>
        Ok(await library.GetOcrLayoutAsync(id, page, ct));

    /// <summary>O PDF original. Aceita Range (206) para o leitor baixar só as partes que precisa.</summary>
    [HttpGet("{id:guid}/file")]
    [Produces("application/pdf")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType(StatusCodes.Status416RangeNotSatisfiable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> File(Guid id, CancellationToken ct)
    {
        long? from = null, to = null;
        var range = Request.GetTypedHeaders().Range;
        if (range is { Unit.Value: "bytes", Ranges.Count: 1 })
        {
            var r = range.Ranges.First();
            (from, to) = (r.From, r.To);
        }

        var result = await library.OpenFileAsync(id, from, to, ct);
        Response.Headers.AcceptRanges = "bytes";
        Response.Headers.CacheControl = "private, no-cache";
        if (result.RangeNotSatisfiable)
        {
            Response.Headers.ContentRange = $"bytes */{result.TotalLength}";
            return StatusCode(StatusCodes.Status416RangeNotSatisfiable);
        }

        await using var file = result.File!;
        var disposition = new ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(result.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();
        Response.ContentType = "application/pdf";
        Response.ContentLength = file.Length;
        if (file.Range is { } served)
        {
            Response.StatusCode = StatusCodes.Status206PartialContent;
            Response.Headers.ContentRange = string.Create(CultureInfo.InvariantCulture, $"bytes {served.From}-{served.To}/{result.TotalLength}");
        }

        await file.Content.CopyToAsync(Response.Body, ct);
        return new EmptyResult();
    }
}

public sealed class UploadDocumentForm
{
    /// <summary>O PDF.</summary>
    public IFormFile? File { get; set; }

    /// <summary>Pasta de destino (opcional).</summary>
    public Guid? FolderId { get; set; }
}
