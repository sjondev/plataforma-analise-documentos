using System.Security.Claims;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace AnaliseDocumentos.Api.Security;

/// <summary>
/// Autenticação do app web por cookie HttpOnly (o JavaScript nunca vê a credencial)
/// mais token antiforgery em toda requisição que altera dados.
/// </summary>
public static class AuthenticationSetup
{
    public const string SessionClaim = "sid";
    public const string CookieName = "ad_session";
    public const string CsrfHeader = "X-XSRF-TOKEN";

    public static IServiceCollection AddPlatformAuthentication(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = SessionStore.LongLifetime;

            // API não redireciona para página de login: responde 401/403.
            options.Events.OnRedirectToLogin = ctx => Respond(ctx, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = ctx => Respond(ctx, StatusCodes.Status403Forbidden);
            options.Events.OnValidatePrincipal = ValidateSessionAsync;
        });

        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = "ad_csrf";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });

        services.AddAuthorization();
        return services;
    }

    private static Task Respond(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    /// <summary>Recusa o cookie se a sessão no servidor foi encerrada (logout, troca de senha, aparelho removido).</summary>
    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var valid = Guid.TryParse(principal?.FindFirstValue(SessionClaim), out var sessionId)
            && Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && await context.HttpContext.RequestServices.GetRequiredService<SessionStore>()
                .ValidateAsync(sessionId, userId, context.HttpContext.RequestAborted);

        if (!valid)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }
}
