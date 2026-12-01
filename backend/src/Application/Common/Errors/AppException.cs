namespace AnaliseDocumentos.Application.Common.Errors;

/// <summary>Erro de negócio esperado. A API traduz cada tipo para um status HTTP com Problem Details.</summary>
public abstract class AppException(string title, string detail) : Exception(detail)
{
    public string Title { get; } = title;
}

/// <summary>O recurso não existe ou não pertence ao usuário (nunca revelamos qual dos dois, para evitar IDOR).</summary>
public sealed class NotFoundException(string detail) : AppException("Recurso não encontrado", detail);

/// <summary>A operação conflita com o estado atual (ex.: documento duplicado, versão desatualizada).</summary>
public sealed class ConflictException(string detail) : AppException("Conflito", detail);

/// <summary>O usuário está autenticado, mas não tem permissão para esta operação.</summary>
public sealed class ForbiddenException(string detail) : AppException("Acesso negado", detail);

/// <summary>Dados de entrada inválidos, com os erros agrupados por campo.</summary>
public sealed class ValidationFailedException(IReadOnlyDictionary<string, string[]> errors)
    : AppException("Dados inválidos", "Um ou mais campos têm valores inválidos.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
