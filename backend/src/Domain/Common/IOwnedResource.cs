namespace AnaliseDocumentos.Domain.Common;

/// <summary>Recurso que pertence a um usuário (documento, pasta, anotação, conversa).</summary>
public interface IOwnedResource
{
    Guid OwnerId { get; }
}
