namespace AnaliseDocumentos.Application.Common.Errors;

/// <summary>Erro de negócio esperado. A API traduz cada tipo para um status HTTP com Problem Details.</summary>
public abstract class AppException(string title, string detail) : Exception(detail)
{
    public string Title { get; } = title;

    /// <summary>Dados extras seguros para o cliente (ex.: id do documento já existente). Vão para o Problem Details.</summary>
    public IDictionary<string, object?> Extensions { get; } = new Dictionary<string, object?>();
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

/// <summary>O arquivo enviado foi recusado (formato inválido, vazio, grande demais ou bloqueado pelo antivírus).</summary>
public sealed class RejectedFileException(string detail) : AppException("Arquivo recusado", detail);

/// <summary>Uma dependência necessária está fora do ar; a operação pode ser repetida mais tarde.</summary>
public sealed class ServiceUnavailableException(string detail) : AppException("Serviço indisponível", detail);

/// <summary>Limite de uso atingido (ex.: cota mensal de IA). Responde 429.</summary>
public sealed class QuotaExceededException(string detail) : AppException("Limite atingido", detail);
