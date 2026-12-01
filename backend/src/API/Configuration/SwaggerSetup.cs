using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace AnaliseDocumentos.Api.Configuration;

/// <summary>Gera um documento OpenAPI por versão da API (v1, v2...).</summary>
public sealed class SwaggerSetup(IApiVersionDescriptionProvider provider) : IConfigureOptions<SwaggerGenOptions>
{
    public void Configure(SwaggerGenOptions options)
    {
        foreach (var description in provider.ApiVersionDescriptions)
        {
            options.SwaggerDoc(description.GroupName, new OpenApiInfo
            {
                Title = "Plataforma de Análise de Documentos — API",
                Version = description.ApiVersion.ToString(),
                Description = description.IsDeprecated ? "Esta versão está obsoleta." : null,
            });
        }

        // Propriedades não anuláveis no C# viram obrigatórias no contrato: o cliente TypeScript não precisa checar null à toa.
        options.SupportNonNullableReferenceTypes();
        options.NonNullableReferenceTypesAsRequired();

        var xml = Path.Combine(AppContext.BaseDirectory, "AnaliseDocumentos.Api.xml");
        if (File.Exists(xml))
        {
            options.IncludeXmlComments(xml);
        }
    }
}
