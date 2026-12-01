using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class AccountRecoveryTests(PlatformFactory factory)
{
    private const string ResetSubject = "Redefinir sua senha";

    private AuthClient NewClient() => new(factory.CreateClient(), factory.Emails);

    [Fact]
    public async Task Registration_sends_a_confirmation_link_to_the_frontend()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);

        var (_, _, link) = factory.Emails.LastLink(email, "Confirme seu e-mail");
        link.GetLeftPart(UriPartial.Path).Should().Be("https://app.exemplo.com/confirmar-email");
    }

    [Fact]
    public async Task Login_requires_confirmed_email_but_wrong_password_still_looks_like_wrong_password()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);

        (await client.LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.LoginAsync(email, "senha-errada-000")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Confirmation_with_tampered_token_is_rejected()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);
        var (userId, token, _) = factory.Emails.LastLink(email, "Confirme seu e-mail");

        var response = await client.PostAsync("/api/v1/auth/confirm-email", new { userId, token = token[..^4] + "AAAA" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Forgot_password_does_not_reveal_whether_the_account_exists()
    {
        var client = NewClient();
        var unknown = AuthClient.NewEmail();

        var response = await client.PostAsync("/api/v1/auth/forgot-password", new { email = unknown });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Emails.SentTo(unknown).Should().BeEmpty();
    }

    [Fact]
    public async Task Password_reset_changes_password_and_ends_every_open_session()
    {
        var email = AuthClient.NewEmail();
        var phone = NewClient();
        await phone.RegisterConfirmedAsync(email);
        await phone.LoginAsync(email);
        (await phone.Http.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        var browser = NewClient();
        (await browser.PostAsync("/api/v1/auth/forgot-password", new { email })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var (userId, token, link) = factory.Emails.LastLink(email, ResetSubject);
        link.GetLeftPart(UriPartial.Path).Should().Be("https://app.exemplo.com/redefinir-senha");

        (await browser.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "nova-senha-456" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await phone.Http.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a sessão antiga foi encerrada");
        (await browser.LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a senha antiga não vale mais");
        (await browser.LoginAsync(email, "nova-senha-456")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reset_link_works_only_once()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        await client.PostAsync("/api/v1/auth/forgot-password", new { email });
        var (userId, token, _) = factory.Emails.LastLink(email, ResetSubject);

        (await client.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "nova-senha-456" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var second = await client.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "outra-senha-789" });

        second.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        errors.GetProperty("token")[0].GetString().Should().Contain("expirou");
    }

    [Fact]
    public async Task Email_escapes_the_user_name_in_html()
    {
        var client = NewClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email, name: "<script>alert(1)</script>");

        var message = factory.Emails.SentTo(email).Single();
        message.HtmlBody.Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }
}
