using System.Globalization;
using AnaliseDocumentos.Application.Audio;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>
/// Áudio baixável do "Ouvir": o servidor transforma o texto do documento (inteiro ou de um capítulo) em MP3,
/// que fica guardado para baixar e ouvir offline. A geração roda em segundo plano; o andamento chega pelo SignalR (audioProgress).
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/documents/{documentId:guid}/audios")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class AudioController(AudioService audios) : ControllerBase
{
    /// <summary>Áudios do documento (prontos, em andamento e com falha), do mais novo para o mais antigo.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AudioResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AudioResponse>>> List(Guid documentId, CancellationToken ct) =>
        Ok(await audios.ListAsync(documentId, ct));

    /// <summary>
    /// Pede um áudio. Sem pageStart/pageEnd = documento inteiro; para um capítulo, informe as páginas e o title.
    /// 202 com o áudio na fila. Se já existe um igual (mesmas páginas, voz e velocidade), responde 200 com ele.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<AudioResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<AudioResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AudioResponse>> Create(Guid documentId, CreateAudioRequest request, CancellationToken ct)
    {
        var (audio, created) = await audios.RequestAsync(documentId, request, ct);
        return created ? StatusCode(StatusCodes.Status202Accepted, audio) : Ok(audio);
    }

    /// <summary>Um áudio e a situação dele (Queued, Generating com progressPercent, Ready ou Failed com failureReason).</summary>
    [HttpGet("{audioId:guid}")]
    [ProducesResponseType<AudioResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AudioResponse>> Get(Guid documentId, Guid audioId, CancellationToken ct) =>
        Ok(await audios.GetAsync(documentId, audioId, ct));

    /// <summary>Tenta de novo um áudio que falhou. 202.</summary>
    [HttpPost("{audioId:guid}/retry")]
    [ProducesResponseType<AudioResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AudioResponse>> Retry(Guid documentId, Guid audioId, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await audios.RetryAsync(documentId, audioId, ct));

    /// <summary>Apaga o áudio (e o arquivo). Se ainda estiver sendo gerado, a geração para.</summary>
    [HttpDelete("{audioId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid documentId, Guid audioId, CancellationToken ct)
    {
        await audios.DeleteAsync(documentId, audioId, ct);
        return NoContent();
    }

    /// <summary>
    /// O MP3. Por padrão vem como anexo (baixar); com download=false vem para tocar no navegador.
    /// Aceita Range (206), para o player pular para qualquer ponto sem baixar tudo.
    /// </summary>
    [HttpGet("{audioId:guid}/file")]
    [Produces("audio/mpeg")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status416RangeNotSatisfiable)]
    public async Task<IActionResult> File(Guid documentId, Guid audioId, [FromQuery] bool download = true, CancellationToken ct = default)
    {
        long? from = null, to = null;
        var range = Request.GetTypedHeaders().Range;
        if (range is { Unit.Value: "bytes", Ranges.Count: 1 })
        {
            var r = range.Ranges.First();
            (from, to) = (r.From, r.To);
        }

        var result = await audios.OpenFileAsync(documentId, audioId, from, to, ct);
        Response.Headers.AcceptRanges = "bytes";
        // O arquivo de um áudio pronto nunca muda: o navegador pode guardar (só para esta pessoa).
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        if (result.RangeNotSatisfiable)
        {
            Response.Headers.ContentRange = $"bytes */{result.TotalLength}";
            return StatusCode(StatusCodes.Status416RangeNotSatisfiable);
        }

        await using var file = result.File!;
        var disposition = new ContentDispositionHeaderValue(download ? "attachment" : "inline");
        disposition.SetHttpFileName(result.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();
        Response.ContentType = "audio/mpeg";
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

/// <summary>Situação do serviço de voz (para a interface saber se oferece o áudio baixável e quais vozes).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/audio")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class AudioStatusController(AudioService audios) : ControllerBase
{
    /// <summary>Se o serviço de voz está no ar (e por que não), o provedor e as vozes disponíveis.</summary>
    [HttpGet("status")]
    [ProducesResponseType<AudioStatusResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AudioStatusResponse>> Status(CancellationToken ct) => Ok(await audios.GetStatusAsync(ct));

    /// <summary>
    /// Para o botão "Baixar áudio" da biblioteca: o áudio do documento inteiro de cada documento (o pronto mais novo, senão o
    /// que está sendo gerado, senão a última falha), numa chamada só. Documentos sem esse áudio não aparecem.
    /// </summary>
    [HttpGet("library")]
    [ProducesResponseType<IReadOnlyList<LibraryAudioResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<LibraryAudioResponse>>> Library(CancellationToken ct) => Ok(await audios.LibraryAsync(ct));
}
