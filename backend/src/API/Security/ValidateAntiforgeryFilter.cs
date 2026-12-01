using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AnaliseDocumentos.Api.Security;

/// <summary>
/// Exige o token antiforgery (cabeçalho X-XSRF-TOKEN) em toda requisição que altera dados.
/// Protege o cookie de sessão contra CSRF. GET, HEAD, OPTIONS e TRACE não alteram dados e passam direto.
/// </summary>
public sealed class ValidateAntiforgeryFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method))
        {
            return;
        }

        if (!await antiforgery.IsRequestValidAsync(context.HttpContext))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Token de segurança inválido",
                Detail = "Recarregue a página e tente de novo.",
            })
            { StatusCode = StatusCodes.Status400BadRequest };
        }
    }
}
