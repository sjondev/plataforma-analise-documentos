using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.Application.Common.Auditing;
using AnaliseDocumentos.Infrastructure.Persistence;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class AuthTests(PlatformFactory factory)
{
    private AuthClient NewClient() => new(factory.CreateClient(), factory.Emails);

    [Fact]
    public async Task Register_login_me_and_logout_work_end_to_end()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();

        await client.RegisterConfirmedAsync(email, name: "Jonatas");

        var login = await client.LoginAsync(email);
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        me.GetProperty("email").GetString().Should().Be(email);
        me.GetProperty("displayName").GetString().Should().Be("Jonatas");

        (await client.Http.PostAsync("/api/v1/auth/logout", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.Http.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Session_cookie_is_http_only_and_not_readable_by_javascript()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        var login = await client.LoginAsync(email);

        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ad_session=", StringComparison.Ordinal));
        cookie.Should().Contain("httponly", Exactly.Once(), because: "o JavaScript não pode ler a credencial");
        cookie.ToUpperInvariant().Should().Contain("SAMESITE=LAX");
    }

    [Fact]
    public async Task Changing_requests_without_csrf_token_are_rejected()
    {
        var http = factory.CreateClient();
        var response = await http.PostAsJsonAsync("/api/v1/auth/register",
            new { email = AuthClient.NewEmail(), password = "senha-forte-123", displayName = "Ana" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Old_cookie_stops_working_after_logout()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        var login = await client.LoginAsync(email);
        var sessionCookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ad_session=", StringComparison.Ordinal)).Split(';')[0];

        await client.Http.PostAsync("/api/v1/auth/logout", null);

        // Alguém que copiou o cookie antes do logout não consegue mais usá-lo.
        var attacker = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        attacker.DefaultRequestHeaders.Add("Cookie", sessionCookie);
        (await attacker.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Invalid_registration_returns_field_errors_in_portuguese()
    {
        var client = NewClient();
        var response = await client.RegisterAsync("nao-e-email", password: "curta", name: "");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        errors.GetProperty("email")[0].GetString().Should().Be("Informe um e-mail válido.");
        errors.GetProperty("password")[0].GetString().Should().Contain("pelo menos 10 caracteres");
        errors.GetProperty("displayName")[0].GetString().Should().Be("Informe seu nome.");
    }

    [Fact]
    public async Task Duplicate_email_is_a_conflict()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);
        (await client.RegisterAsync(email.ToUpperInvariant())).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_answer()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);

        var wrong = await client.LoginAsync(email, "senha-errada-000");
        var unknown = await client.LoginAsync(AuthClient.NewEmail(), "senha-errada-000");

        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unknown.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var a = (await wrong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        var b = (await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        a.Should().Be(b);
    }

    [Fact]
    public async Task Account_is_locked_after_five_wrong_passwords_even_for_the_right_one()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);

        for (var i = 0; i < 4; i++)
        {
            (await client.LoginAsync(email, "senha-errada-000")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        (await client.LoginAsync(email, "senha-errada-000")).StatusCode.Should().Be((HttpStatusCode)423);
        (await client.LoginAsync(email)).StatusCode.Should().Be((HttpStatusCode)423);
    }

    [Fact]
    public async Task Login_and_logout_are_audited_without_secrets()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        await client.LoginAsync(email, "senha-errada-000");
        await client.LoginAsync(email);
        await client.Http.PostAsync("/api/v1/auth/logout", null);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = (await db.Users.SingleAsync(u => u.Email == email)).Id;
        var events = await db.AuditEvents.Where(e => e.UserId == userId).OrderBy(e => e.OccurredAt).ToListAsync();

        events.Select(e => e.Type).Should().ContainInOrder(
            AuditEventTypes.UserRegistered, AuditEventTypes.LoginFailed, AuditEventTypes.LoginSucceeded, AuditEventTypes.LoggedOut);
        events.Should().NotContain(e => e.Details != null && e.Details.Contains("senha", StringComparison.OrdinalIgnoreCase));
    }
}
