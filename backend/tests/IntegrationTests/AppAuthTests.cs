using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AnaliseDocumentos.IntegrationTests;

/// <summary>Login do aplicativo do celular: access token curto, refresh token com rotação e sessão no servidor.</summary>
[Collection(PlatformTestGroup.Name)]
public sealed class AppAuthTests(PlatformFactory factory)
{
    private const string Password = "senha-forte-123";

    /// <summary>Cliente sem cookies, como o aplicativo.</summary>
    private HttpClient NewApp()
    {
        var http = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        http.DefaultRequestHeaders.Add("X-App-Client", "teste");
        return http;
    }

    private async Task<string> NewConfirmedUserAsync()
    {
        var email = AuthClient.NewEmail();
        await new AuthClient(factory.CreateClient(), factory.Emails).RegisterConfirmedAsync(email);
        return email;
    }

    private static async Task<JsonElement> LoginAsync(HttpClient app, string email)
    {
        var response = await app.PostAsJsonAsync("/api/v1/auth/app/login", new { email, password = Password });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Contains("Set-Cookie").Should().BeFalse(because: "o aplicativo não usa cookie");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage WithToken(HttpMethod method, string url, string accessToken, object? body = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    [Fact]
    public async Task App_login_gives_tokens_that_work_without_cookie_or_csrf()
    {
        var email = await NewConfirmedUserAsync();
        var app = NewApp();

        var tokens = await LoginAsync(app, email);
        var access = tokens.GetProperty("accessToken").GetString()!;
        tokens.GetProperty("refreshToken").GetString().Should().NotBeNullOrEmpty();
        tokens.GetProperty("user").GetProperty("email").GetString().Should().Be(email);
        var expires = tokens.GetProperty("accessTokenExpiresAt").GetDateTimeOffset();
        expires.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));

        var me = await app.SendAsync(WithToken(HttpMethod.Get, "/api/v1/auth/me", access));
        me.StatusCode.Should().Be(HttpStatusCode.OK);

        // Alterar dados com o token não pede CSRF (não há cookie para um site de terceiros abusar).
        var folder = await app.SendAsync(WithToken(HttpMethod.Post, "/api/v1/folders", access, new { name = "Do celular" }));
        folder.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Without_token_the_app_gets_401()
    {
        var app = NewApp();
        (await app.GetAsync("/api/v1/documents")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await app.SendAsync(WithToken(HttpMethod.Get, "/api/v1/documents", "token-inventado"))).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_reusing_an_old_one_ends_the_session()
    {
        var email = await NewConfirmedUserAsync();
        var app = NewApp();
        var first = await LoginAsync(app, email);
        var oldRefresh = first.GetProperty("refreshToken").GetString()!;

        var refreshed = await app.PostAsJsonAsync("/api/v1/auth/app/refresh", new { refreshToken = oldRefresh });
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        var newRefresh = second.GetProperty("refreshToken").GetString()!;
        var newAccess = second.GetProperty("accessToken").GetString()!;
        newRefresh.Should().NotBe(oldRefresh);
        (await app.SendAsync(WithToken(HttpMethod.Get, "/api/v1/auth/me", newAccess))).StatusCode.Should().Be(HttpStatusCode.OK);

        // Alguém copiou o token antigo e tenta usar: a sessão inteira cai, inclusive o token novo.
        (await app.PostAsJsonAsync("/api/v1/auth/app/refresh", new { refreshToken = oldRefresh })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await app.PostAsJsonAsync("/api/v1/auth/app/refresh", new { refreshToken = newRefresh })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await app.SendAsync(WithToken(HttpMethod.Get, "/api/v1/auth/me", newAccess))).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized, because: "o access token da sessão encerrada para de valer na hora");
    }

    [Fact]
    public async Task App_logout_ends_the_session_immediately()
    {
        var email = await NewConfirmedUserAsync();
        var app = NewApp();
        var tokens = await LoginAsync(app, email);
        var access = tokens.GetProperty("accessToken").GetString()!;
        var refresh = tokens.GetProperty("refreshToken").GetString()!;

        (await app.PostAsJsonAsync("/api/v1/auth/app/logout", new { refreshToken = refresh })).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        (await app.SendAsync(WithToken(HttpMethod.Get, "/api/v1/auth/me", access))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await app.PostAsJsonAsync("/api/v1/auth/app/refresh", new { refreshToken = refresh })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Password_reset_ends_app_sessions_too()
    {
        var email = await NewConfirmedUserAsync();
        var app = NewApp();
        var tokens = await LoginAsync(app, email);

        (await app.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var (userId, token, _) = factory.Emails.LastLink(email, "Redefinir sua senha");
        (await app.PostAsJsonAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "outra-senha-forte-456" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await app.SendAsync(WithToken(HttpMethod.Get, "/api/v1/auth/me", tokens.GetProperty("accessToken").GetString()!)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await app.PostAsJsonAsync("/api/v1/auth/app/refresh", new { refreshToken = tokens.GetProperty("refreshToken").GetString() }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task App_login_follows_the_same_rules_as_the_web()
    {
        var app = NewApp();
        var unconfirmed = AuthClient.NewEmail();
        (await app.PostAsJsonAsync("/api/v1/auth/register", new { email = unconfirmed, password = Password, displayName = "Ana" }))
            .StatusCode.Should().Be(HttpStatusCode.Created, because: "o aplicativo cadastra sem CSRF, pelo cabeçalho X-App-Client");

        (await app.PostAsJsonAsync("/api/v1/auth/app/login", new { email = unconfirmed, password = Password })).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, because: "e-mail não confirmado não entra");
        (await app.PostAsJsonAsync("/api/v1/auth/app/login", new { email = unconfirmed, password = "senha-errada-000" })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_session_cookie_still_requires_csrf_even_with_the_app_header()
    {
        var web = new AuthClient(factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false }), factory.Emails);
        var email = AuthClient.NewEmail();
        var browser = new AuthClient(factory.CreateClient(), factory.Emails);
        await browser.RegisterConfirmedAsync(email);
        var login = await browser.LoginAsync(email);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ad_session=", StringComparison.Ordinal)).Split(';')[0];

        web.Http.DefaultRequestHeaders.Add("Cookie", cookie);
        web.Http.DefaultRequestHeaders.Add("X-App-Client", "falso");
        (await web.Http.PostAsJsonAsync("/api/v1/folders", new { name = "CSRF" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
