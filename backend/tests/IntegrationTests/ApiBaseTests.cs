using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.IntegrationTests.Infrastructure;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class ApiBaseTests(PlatformFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Live_health_check_responds_healthy()
    {
        var response = await _client.GetAsync("/health/live");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("Healthy");
    }

    [Fact]
    public async Task Ready_health_check_verifies_every_real_dependency()
    {
        var response = await _client.GetAsync("/health/ready");
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        using var document = JsonDocument.Parse(text);
        var body = document.RootElement;
        body.GetProperty("status").GetString().Should().Be("Healthy");
        body.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("name").GetString())
            .Should().BeEquivalentTo("self", "sqlserver", "redis", "masstransit-bus", "storage", "antivirus", "qdrant", "embeddings");
        text.Should().NotContain("exception", because: "detalhes internos não podem vazar");
    }

    [Fact]
    public async Task Versioned_endpoint_answers_on_v1()
    {
        var response = await _client.GetAsync("/api/v1/system/info");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.GetValues("api-supported-versions").Should().Contain("1.0");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("environment").GetString().Should().Be("Development");
    }

    [Fact]
    public async Task Unknown_api_version_is_rejected()
    {
        // Sem login, rotas desconhecidas respondem 401 (não revelamos quais rotas existem).
        var response = await _client.GetAsync("/api/v9/system/info");
        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Unexpected_error_returns_problem_details_without_internal_message()
    {
        var response = await _client.GetAsync("/test/boom");
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var text = await response.Content.ReadAsStringAsync();
        text.Should().NotContain("segredo123");
        using var document = JsonDocument.Parse(text);
        var body = document.RootElement;
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Business_errors_map_to_their_status_codes()
    {
        (await _client.GetAsync("/test/not-found")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var invalid = await _client.GetAsync("/test/invalid");
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("errors").GetProperty("nome")[0].GetString().Should().Be("O nome é obrigatório.");
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details()
    {
        var response = await _client.GetAsync("/nao-existe");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "sem login, a regra padrão fecha qualquer rota");
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Swagger_document_is_published_in_development()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        text.Should().Contain("/api/v1/system/info").And.Contain("/api/v1/documents/{id}/file").And.Contain("/api/v1/folders")
            .And.Contain("/api/v1/conversations/{id}/messages").And.Contain("/api/v1/documents/{documentId}/coverage");

        // OPENAPI_EXPORT=caminho grava o contrato (usado para gerar os tipos do frontend: npm run api:types).
        var export = Environment.GetEnvironmentVariable("OPENAPI_EXPORT");
        if (!string.IsNullOrWhiteSpace(export))
        {
            using var parsed = JsonDocument.Parse(text);
            await File.WriteAllTextAsync(export, JsonSerializer.Serialize(parsed.RootElement, ExportOptions) + "\n");
        }
    }

    private static readonly JsonSerializerOptions ExportOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
