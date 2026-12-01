using AnaliseDocumentos.Application.Common.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AnaliseDocumentos.Infrastructure.Identity;

public static class RoleSeeder
{
    /// <summary>Cria os papéis que ainda não existem. Pode rodar várias vezes.</summary>
    public static async Task EnsureRolesAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var name in Roles.All)
        {
            if (!await roles.RoleExistsAsync(name).ConfigureAwait(false))
            {
                var result = await roles.CreateAsync(new IdentityRole<Guid>(name) { Id = Guid.NewGuid() }).ConfigureAwait(false);
                if (!result.Succeeded && !await roles.RoleExistsAsync(name).ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"Não foi possível criar o papel {name}.");
                }
            }
        }
    }
}
