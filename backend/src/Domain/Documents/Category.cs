using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Documents;

/// <summary>
/// Categoria do documento (ex.: "Contratos", "Estudos"). Diferente da pasta (onde o arquivo fica) e das etiquetas
/// (várias por documento): cada documento tem no máximo uma categoria, usada para filtrar e agrupar a biblioteca.
/// </summary>
public sealed class Category : Entity, IOwnedResource
{
    public const int MaxNameLength = 60;

    /// <summary>Cores disponíveis (a interface mapeia cada nome para uma cor que funciona nos temas claro e escuro).</summary>
    public static readonly IReadOnlySet<string> Colors = new HashSet<string>(StringComparer.Ordinal)
    {
        "gray", "blue", "green", "yellow", "orange", "red", "purple", "pink",
    };

    private Category()
    {
    }

    public Category(Guid ownerId, string name, string color, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("O dono da categoria é obrigatório.", nameof(ownerId));
        }

        OwnerId = ownerId;
        CreatedAt = now;
        Update(name, color);
    }

    public Guid OwnerId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string NormalizedName { get; private set; } = string.Empty;

    public string Color { get; private set; } = "gray";

    public DateTimeOffset CreatedAt { get; private set; }

    public void Update(string name, string color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Colors.Contains(color))
        {
            throw new ArgumentException("Cor de categoria inválida.", nameof(color));
        }

        var trimmed = name.Trim();
        Name = trimmed.Length <= MaxNameLength ? trimmed : trimmed[..MaxNameLength];
        NormalizedName = Name.ToUpperInvariant();
        Color = color;
    }
}
