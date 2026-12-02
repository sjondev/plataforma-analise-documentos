using System.Text.Json;
using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Chat;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Chat com documentos (RAG): conversas, histórico e perguntas com resposta em streaming.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/conversations")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class ConversationsController(ChatService chat, IOptions<JsonOptions> json) : ControllerBase
{
    /// <summary>Cria uma conversa sobre 1 a 10 documentos do usuário.</summary>
    [HttpPost]
    [ProducesResponseType<ConversationDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationDetail>> Create(CreateConversationRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await chat.CreateAsync(request, ct));

    /// <summary>Conversas do usuário (mais recentes primeiro). Com documentId, só as que incluem aquele documento.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ConversationSummary>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ConversationSummary>>> List([FromQuery] Guid? documentId, CancellationToken ct) =>
        Ok(await chat.ListAsync(documentId, ct));

    /// <summary>Conversa com todas as mensagens e referências.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ConversationDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationDetail>> Get(Guid id, CancellationToken ct) => Ok(await chat.GetAsync(id, ct));

    /// <summary>Renomeia a conversa.</summary>
    [HttpPut("{id:guid}/title")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Rename(Guid id, RenameConversationRequest request, CancellationToken ct)
    {
        await chat.RenameAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>Apaga a conversa e as mensagens (os documentos continuam).</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await chat.DeleteAsync(id, ct);
        return NoContent();
    }

    /// <summary>
    /// Faz uma pergunta. A resposta chega em Server-Sent Events (text/event-stream), na ordem:
    /// <c>sources</c> (trechos encontrados), vários <c>delta</c> (texto), opcionalmente <c>error</c>, e <c>done</c>
    /// (mensagem salva com as referências usadas). Erros antes do streaming (conversa de outro usuário, IA não configurada,
    /// documento ainda processando, cota) voltam como Problem Details com o status HTTP normal.
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    [EnableRateLimiting(HttpSecuritySetup.AiRateLimit)]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task Ask(Guid id, AskRequest request, CancellationToken ct)
    {
        var events = await chat.AskAsync(id, request, ct);
        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-transform";
        Response.Headers["X-Accel-Buffering"] = "no"; // nginx não segura o streaming
        await Response.Body.FlushAsync(ct);

        var options = json.Value.JsonSerializerOptions;
        await foreach (var e in events.WithCancellation(ct))
        {
            var data = JsonSerializer.Serialize(e, e.GetType(), options);
            await Response.WriteAsync($"event: {e.Type}\ndata: {data}\n\n", ct);
            await Response.Body.FlushAsync(ct);
        }
    }
}
