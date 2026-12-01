using System.Security.Claims;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Common;
using Microsoft.AspNetCore.Authorization;

namespace AnaliseDocumentos.Api.Authorization;

/// <summary>
/// Regra padrão: toda rota exige login, a não ser que declare [AllowAnonymous].
/// Esquecer um atributo fecha a rota em vez de abri-la.
/// </summary>
public static class AuthorizationSetup
{
    public static IServiceCollection AddPlatformAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Admin, p => p.RequireAuthenticatedUser().RequireRole(Roles.Admin))
            .AddPolicy(Policies.ResourceOwner, p => p.RequireAuthenticatedUser().AddRequirements(new OwnerRequirement()));

        services.AddSingleton<IAuthorizationHandler, OwnerHandler>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        return services;
    }
}

public sealed class OwnerRequirement : IAuthorizationRequirement;

/// <summary>
/// Só o dono acessa o recurso. Administrador NÃO tem exceção: documentos são dados pessoais (LGPD)
/// e suporte nunca precisa ler o conteúdo de outra pessoa.
/// </summary>
public sealed class OwnerHandler : AuthorizationHandler<OwnerRequirement, IOwnedResource>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, OwnerRequirement requirement, IOwnedResource resource)
    {
        if (Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) && resource.OwnerId == userId)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? Id => Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public bool IsAuthenticated => accessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public Guid RequiredId => Id ?? throw new UnauthorizedAccessException("Esta operação exige login.");
}
