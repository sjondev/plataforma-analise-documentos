using AnaliseDocumentos.Application.Common.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;

namespace AnaliseDocumentos.IntegrationTests.Infrastructure;

/// <summary>Rotas que só existem nos testes, para provar o tratamento global de exceções.</summary>
internal sealed class TestEndpoints : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);
        app.UseEndpoints(e =>
        {
            e.MapGet("/test/boom", (Func<string>)(() => throw new InvalidOperationException("senha=segredo123")));
            e.MapGet("/test/not-found", (Func<string>)(() => throw new NotFoundException("Documento não encontrado.")));
            e.MapGet("/test/invalid", (Func<string>)(() => throw new ValidationFailedException(
                new Dictionary<string, string[]> { ["nome"] = ["O nome é obrigatório."] })));
        });
    };
}
