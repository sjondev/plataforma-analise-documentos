using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>Rotas que só existem nos testes, para provar tratamento de erros e regras de autorização.</summary>
internal sealed class TestEndpoints : IStartupFilter
{
    private sealed record OwnedThing(Guid OwnerId) : IOwnedResource;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);
        app.UseEndpoints(e =>
        {
            e.MapGet("/test/boom", (Func<string>)(() => throw new InvalidOperationException("senha=segredo123"))).AllowAnonymous();
            e.MapGet("/test/not-found", (Func<string>)(() => throw new NotFoundException("Documento não encontrado."))).AllowAnonymous();
            e.MapGet("/test/invalid", (Func<string>)(() => throw new ValidationFailedException(
                new Dictionary<string, string[]> { ["nome"] = ["O nome é obrigatório."] }))).AllowAnonymous();

            // Rota sem nenhum atributo: a regra padrão precisa fechá-la.
            e.MapGet("/test/sem-atributo", () => "aberta?");
            e.MapGet("/test/admin", () => "ok").RequireAuthorization(Policies.Admin);
            e.MapGet("/test/coisa/{ownerId:guid}", async (Guid ownerId, HttpContext ctx, IAuthorizationService auth) =>
            {
                var result = await auth.AuthorizeAsync(ctx.User, new OwnedThing(ownerId), Policies.ResourceOwner);
                // 404 e não 403: não confirmamos que o recurso de outra pessoa existe.
                return result.Succeeded ? Results.Ok("sua") : Results.NotFound();
            });
            e.MapGet("/test/whoami", (ICurrentUser user) => user.RequiredId.ToString()).AllowAnonymous();
        });
    };
}
