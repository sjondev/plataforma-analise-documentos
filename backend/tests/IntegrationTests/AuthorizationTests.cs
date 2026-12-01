using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Infrastructure.Identity;
using AnaliseDocumentos.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.IntegrationTests;

[Collection(PlatformTestGroup.Name)]
public sealed class AuthorizationTests(PlatformFactory factory)
{
    private async Task<(AuthClient Client, Guid UserId)> LoggedInAsync(bool admin = false)
    {
        var client = new AuthClient(factory.CreateClient(), factory.Emails);
        var email = AuthClient.NewEmail();
        await client.RegisterConfirmedAsync(email);
        if (admin)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.AddToRoleAsync((await users.FindByEmailAsync(email))!, Roles.Admin);
        }

        (await client.LoginAsync(email)).EnsureSuccessStatusCode();
        var me = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        return (client, me.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Routes_without_attributes_require_login_by_default()
    {
        var anonymous = factory.CreateClient();
        (await anonymous.GetAsync("/test/sem-atributo")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (client, _) = await LoggedInAsync();
        (await client.Http.GetAsync("/test/sem-atributo")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task New_users_get_the_user_role()
    {
        var (client, _) = await LoggedInAsync();
        var me = await client.Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).Should().Equal(Roles.User);
    }

    [Fact]
    public async Task Admin_policy_requires_the_admin_role()
    {
        var (user, _) = await LoggedInAsync();
        (await user.Http.GetAsync("/test/admin")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (admin, _) = await LoggedInAsync(admin: true);
        (await admin.Http.GetAsync("/test/admin")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_the_owner_reaches_a_resource_not_even_an_admin()
    {
        var (owner, ownerId) = await LoggedInAsync();
        var (other, _) = await LoggedInAsync();
        var (admin, _) = await LoggedInAsync(admin: true);

        (await owner.Http.GetAsync($"/test/coisa/{ownerId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.Http.GetAsync($"/test/coisa/{ownerId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.Http.GetAsync($"/test/coisa/{ownerId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Current_user_without_login_is_a_401_problem()
    {
        var response = await factory.CreateClient().GetAsync("/test/whoami");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Public_routes_stay_public()
    {
        var anonymous = factory.CreateClient();
        (await anonymous.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonymous.GetAsync("/api/v1/system/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonymous.GetAsync("/api/v1/auth/csrf")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Logged_in_user_gets_404_problem_for_unknown_route()
    {
        var (client, _) = await LoggedInAsync();
        var response = await client.Http.GetAsync("/nao-existe");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }
}
