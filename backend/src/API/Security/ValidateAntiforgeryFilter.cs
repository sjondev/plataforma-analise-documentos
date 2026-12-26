using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AnaliseDocumentos.Api.Security;

/// <summary>
/// Exige o token antiforgery (cabeçalho X-XSRF-TOKEN) em toda requisição que altera dados.
/// Protege o cookie de sessão contra CSRF. GET, HEAD, OPTIONS e TRACE não alteram dados e passam direto.
/// O aplicativo do celular não usa cookie: CSRF não se aplica a ele. Ele se identifica pelo cabeçalho
/// Authorization: Bearer ou X-App-Client, que um site de terceiros não consegue mandar pelo navegador
/// (exigiria CORS, que a API não libera). Se houver cookie de sessão, o token continua obrigatório.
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

        if (IsAppRequest(context.HttpContext.Request))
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

    public const string AppClientHeader = "X-App-Client";

    private static bool IsAppRequest(HttpRequest request) =>
        !request.Cookies.ContainsKey(AuthenticationSetup.CookieName)
        && (AuthenticationSetup.HasAppToken(request) || request.Headers.ContainsKey(AppClientHeader));
}
