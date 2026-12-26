using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Documents;

/// <summary>
/// Destaque e/ou anotação pessoal presa a um trecho do PDF. <see cref="RectsJson"/> guarda os retângulos do trecho em
/// coordenadas relativas à página (0 a 1), então o destaque continua no lugar com qualquer zoom ou tamanho de tela.
/// Sem retângulos, é uma anotação da página inteira.
/// </summary>
public sealed class Highlight : Entity, IOwnedResource
{
    public const int MaxQuoteLength = 2000;
    public const int MaxNoteLength = 4000;
    public const int MaxRectsJsonLength = 8000;

    public static readonly IReadOnlySet<string> Colors = new HashSet<string>(StringComparer.Ordinal) { "yellow", "green", "blue", "pink" };

    private Highlight()
    {
    }

    public Highlight(Guid documentId, Guid ownerId, int page, string? rectsJson, string? quote, string color, string? note, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        if (rectsJson is { Length: > MaxRectsJsonLength })
        {
            throw new ArgumentException("Trecho grande demais para destacar de uma vez.", nameof(rectsJson));
        }

        DocumentId = documentId;
        OwnerId = ownerId;
        Page = page;
        RectsJson = string.IsNullOrWhiteSpace(rectsJson) ? null : rectsJson;
        Quote = Clip(quote, MaxQuoteLength);
        CreatedAt = now;
        Update(color, note, now);
        if (RectsJson is null && Note is null)
        {
            throw new ArgumentException("Uma anotação de página precisa de texto.", nameof(note));
        }
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public int Page { get; private set; }

    public string? RectsJson { get; private set; }

    /// <summary>Texto destacado, como aparece no PDF (para listar e buscar sem abrir o PDF).</summary>
    public string? Quote { get; private set; }

    public string Color { get; private set; } = "yellow";

    public string? Note { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public void Update(string color, string? note, DateTimeOffset now)
    {
        if (!Colors.Contains(color))
        {
            throw new ArgumentException("Cor de destaque inválida.", nameof(color));
        }

        Color = color;
        Note = Clip(note, MaxNoteLength);
        UpdatedAt = now;
    }

    private static string? Clip(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}
