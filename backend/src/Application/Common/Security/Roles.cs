namespace AnaliseDocumentos.Application.Common.Security;

public static class Roles
{
    /// <summary>Todo usuário cadastrado.</summary>
    public const string User = "Usuario";

    /// <summary>Opera a plataforma (métricas, limites, suporte). Não lê documentos de outros usuários.</summary>
    public const string Admin = "Administrador";

    public static readonly IReadOnlyList<string> All = [User, Admin];
}

public static class Policies
{
    public const string Admin = "Admin";
    public const string ResourceOwner = "ResourceOwner";
}

/// <summary>Usuário da requisição atual, sem depender de HTTP na camada Application.</summary>
public interface ICurrentUser
{
    Guid? Id { get; }

    bool IsAuthenticated { get; }

    /// <summary>Id do usuário ou exceção se não houver login (use em casos de uso que exigem login).</summary>
    Guid RequiredId { get; }
}
