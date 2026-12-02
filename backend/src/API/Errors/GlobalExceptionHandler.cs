using AnaliseDocumentos.Application.Common.Errors;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AnaliseDocumentos.Api.Errors;

/// <summary>
/// Converte qualquer exceção não tratada em Problem Details (RFC 9457).
/// Erros inesperados nunca expõem mensagem ou stack trace ao cliente; ficam só no log, ligados pelo traceId.
/// </summary>
public sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // O cliente desistiu da requisição; não é erro do servidor.
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var (status, problem) = exception switch
        {
            ValidationFailedException v => (StatusCodes.Status400BadRequest,
                new ValidationProblemDetails(v.Errors.ToDictionary(e => e.Key, e => e.Value)) { Title = v.Title, Detail = v.Message }),
            NotFoundException e => (StatusCodes.Status404NotFound, new ProblemDetails { Title = e.Title, Detail = e.Message }),
            ConflictException e => (StatusCodes.Status409Conflict, new ProblemDetails { Title = e.Title, Detail = e.Message }),
            RejectedFileException e => (StatusCodes.Status422UnprocessableEntity, new ProblemDetails { Title = e.Title, Detail = e.Message }),
            QuotaExceededException e => (StatusCodes.Status429TooManyRequests, new ProblemDetails { Title = e.Title, Detail = e.Message }),
            ServiceUnavailableException e => (StatusCodes.Status503ServiceUnavailable, new ProblemDetails { Title = e.Title, Detail = e.Message }),
            ForbiddenException e => (StatusCodes.Status403Forbidden, new ProblemDetails { Title = e.Title, Detail = e.Message }),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, new ProblemDetails { Title = "Login necessário", Detail = "Entre na sua conta para continuar." }),
            InvalidDataException e when e.Message.Contains("length limit", StringComparison.OrdinalIgnoreCase) =>
                (StatusCodes.Status413PayloadTooLarge, new ProblemDetails { Title = "Arquivo grande demais", Detail = "O arquivo passa do tamanho máximo permitido." }),
            InvalidDataException => (StatusCodes.Status400BadRequest, new ProblemDetails { Title = "Requisição inválida", Detail = "O envio não pôde ser lido." }),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                (StatusCodes.Status413PayloadTooLarge, new ProblemDetails { Title = "Arquivo grande demais", Detail = "O arquivo passa do tamanho máximo permitido." }),
            BadHttpRequestException e => (e.StatusCode, new ProblemDetails { Title = "Requisição inválida", Detail = "A requisição não pôde ser lida." }),
            _ => (StatusCodes.Status500InternalServerError, new ProblemDetails
            {
                Title = "Erro interno",
                Detail = "Ocorreu um erro inesperado. Se continuar, informe o código de rastreio ao suporte.",
            }),
        };

        if (status >= 500)
        {
            LogUnhandled(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        }

        if (exception is AppException app)
        {
            foreach (var (key, value) in app.Extensions)
            {
                problem.Extensions[key] = value;
            }
        }

        problem.Status = status;
        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Erro não tratado em {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, string path);
}
