using System.Net;
using System.Net.Http.Json;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class HttpSecurityTests(PlatformFactory factory)
{
    [Fact]
    public async Task Responses_carry_security_headers()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/system/info");
        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("no-referrer");
        response.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'none'");
    }

    [Fact]
    public async Task Cors_allows_only_the_configured_frontend()
    {
        var client = factory.CreateClient();

        using var allowed = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        allowed.Headers.Add("Origin", "https://app.exemplo.com");
        allowed.Headers.Add("Access-Control-Request-Method", "POST");
        allowed.Headers.Add("Access-Control-Request-Headers", "content-type,x-xsrf-token");
        var ok = await client.SendAsync(allowed);
        ok.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("https://app.exemplo.com");
        ok.Headers.GetValues("Access-Control-Allow-Credentials").Should().Equal("true");

        using var blocked = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        blocked.Headers.Add("Origin", "https://site-malicioso.com");
        blocked.Headers.Add("Access-Control-Request-Method", "POST");
        var denied = await client.SendAsync(blocked);
        denied.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task Login_attempts_are_rate_limited_with_a_clear_message()
    {
        using var strict = factory.WithWebHostBuilder(b => b.UseSetting("Security:AuthAttemptsPerMinute", "3"));
        var client = new AuthClient(strict.CreateClient());

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            statuses.Add((await client.LoginAsync(AuthClient.NewEmail(), "senha-errada-000")).StatusCode);
        }

        statuses.Take(3).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses.Skip(3).Should().AllBeEquivalentTo(HttpStatusCode.TooManyRequests);

        var limited = await client.LoginAsync(AuthClient.NewEmail(), "senha-errada-000");
        limited.Headers.Contains("Retry-After").Should().BeTrue();
        (await limited.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("title").GetString().Should().Be("Muitas requisições");
    }
}
