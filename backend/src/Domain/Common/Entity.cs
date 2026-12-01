namespace AnaliseDocumentos.Domain.Common;

/// <summary>Base das entidades com identidade própria.</summary>
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.NewGuid();
}
