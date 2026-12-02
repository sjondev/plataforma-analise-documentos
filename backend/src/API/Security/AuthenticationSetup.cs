using System.Security.Claims;
using AnaliseDocumentos.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace AnaliseDocumentos.Api.Security;

/// <summary>
/// Autenticação do app web por cookie HttpOnly (o JavaScript nunca vê a credencial)
/// mais token antiforgery em toda requisição que altera dados.
/// O aplicativo do celular usa access token curto (cabeçalho Authorization: Bearer) e refresh token
/// guardado no armazenamento seguro do aparelho. Os dois caminhos usam a mesma sessão no servidor.
/// </summary>
public static class AuthenticationSetup
{
    public const string SessionClaim = "sid";
    public const string CookieName = "ad_session";
    public const string CsrfHeader = "X-XSRF-TOKEN";
    public const string PlatformScheme = "Plataforma";
    public const string AppScheme = "AppToken";
    public static readonly TimeSpan AppAccessTokenLifetime = TimeSpan.FromMinutes(15);

    public static IServiceCollection AddPlatformAuthentication(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddAuthentication(PlatformScheme)
            .AddPolicyScheme(PlatformScheme, "Cookie ou token do aplicativo", options =>
                options.ForwardDefaultSelector = ctx => HasAppToken(ctx.Request) ? AppScheme : IdentityConstants.ApplicationScheme)
            .AddBearerToken(AppScheme, options =>
            {
                options.BearerTokenExpiration = AppAccessTokenLifetime;
                options.Events.OnMessageReceived = ctx =>
                {
                    // O SignalR não manda cabeçalho no WebSocket: o app passa o token na query, só no hub.
                    if (ctx.Request.Path.StartsWithSegments("/api/hubs") && ctx.Request.Query["access_token"] is { Count: > 0 } token)
                    {
                        ctx.Token = token;
                    }

                    return Task.CompletedTask;
                };
            });
        services.AddAuthentication().AddIdentityCookies();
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

        return services;
    }

    /// <summary>Requisição do aplicativo: cabeçalho Bearer, ou token na query do hub do SignalR.</summary>
    public static bool HasAppToken(HttpRequest request) =>
        request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        || (request.Path.StartsWithSegments("/api/hubs") && request.Query.ContainsKey("access_token"));

    /// <summary>
    /// Recusa o access token do aplicativo se a sessão foi encerrada (sair, troca de senha, conta excluída),
    /// sem esperar os 15 minutos do token vencerem. Igual ao que o cookie faz em <see cref="ValidateSessionAsync"/>.
    /// </summary>
    public static IApplicationBuilder UseAppSessionValidation(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.User.Identity?.IsAuthenticated == true && HasAppToken(context.Request))
        {
            var valid = Guid.TryParse(context.User.FindFirstValue(SessionClaim), out var sessionId)
                && Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                && await context.RequestServices.GetRequiredService<SessionStore>().ValidateAsync(sessionId, userId, context.RequestAborted);
            if (!valid)
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
            }
        }

        await next(context);
    });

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
