using Microsoft.AspNetCore.Identity;

namespace AnaliseDocumentos.Infrastructure.Identity;

/// <summary>Usuário do ASP.NET Core Identity. Regras de negócio referenciam só o Id.</summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}
