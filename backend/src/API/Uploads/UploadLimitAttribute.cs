using AnaliseDocumentos.Application.Documents;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace AnaliseDocumentos.Api.Uploads;

/// <summary>
/// Libera corpo maior só nesta rota (o padrão global continua 30 MB) usando o limite configurado
/// em Documents:MaxFileSizeBytes + 1 MB de folga para o multipart. Roda antes da leitura do corpo.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UploadLimitAttribute : Attribute, IResourceFilter, IOrderedFilter
{
    public int Order => int.MinValue;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var max = context.HttpContext.RequestServices.GetRequiredService<IOptions<DocumentOptions>>().Value.MaxFileSizeBytes;
        var limit = max + (1024 * 1024);

        if (context.HttpContext.Request.ContentLength > limit)
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status413PayloadTooLarge,
                Title = "Arquivo grande demais",
                Detail = $"O arquivo passa do limite de {max / (1024 * 1024)} MB.",
            })
            { StatusCode = StatusCodes.Status413PayloadTooLarge };
            return;
        }

        var bodySize = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySize is { IsReadOnly: false })
        {
            bodySize.MaxRequestBodySize = limit;
        }

        context.HttpContext.Features.Set<IFormFeature>(new FormFeature(
            context.HttpContext.Request,
            new FormOptions { MultipartBodyLengthLimit = limit }));
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
