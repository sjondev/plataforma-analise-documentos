using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.Application.Common.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

public sealed class ApiBaseTests(ApiBaseTests.Factory factory) : IClassFixture<ApiBaseTests.Factory>
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services => services.AddTransient<IStartupFilter, FailingEndpoints>());
        }
    }

    /// <summary>Rotas que só existem no teste, para provar o tratamento global de exceções.</summary>
    private sealed class FailingEndpoints : IStartupFilter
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
    public async Task Ready_health_check_responds_without_leaking_details()
    {
        var response = await _client.GetAsync("/health/ready");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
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
        var response = await _client.GetAsync("/api/v9/system/info");
        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Unexpected_error_returns_problem_details_without_internal_message()
    {
        var response = await _client.GetAsync("/test/boom");
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var text = await response.Content.ReadAsStringAsync();
        text.Should().NotContain("segredo123");
        var body = JsonDocument.Parse(text).RootElement;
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
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Swagger_document_is_published_in_development()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        text.Should().Contain("/api/v1/system/info");
    }
}
