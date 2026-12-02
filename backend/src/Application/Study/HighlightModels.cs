using AnaliseDocumentos.Domain.Documents;
using FluentValidation;

namespace AnaliseDocumentos.Application.Study;

/// <summary>Retângulo do trecho em coordenadas relativas à página (0 a 1, origem no canto superior esquerdo).</summary>
public sealed record HighlightRect(double X, double Y, double W, double H);

public sealed record CreateHighlightRequest(int Page, IReadOnlyList<HighlightRect>? Rects, string? Quote, string Color, string? Note);

public sealed record UpdateHighlightRequest(string Color, string? Note);

public sealed record HighlightResponse(
    Guid Id,
    Guid DocumentId,
    int Page,
    IReadOnlyList<HighlightRect> Rects,
    string? Quote,
    string Color,
    string? Note,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed class CreateHighlightRequestValidator : AbstractValidator<CreateHighlightRequest>
{
    public const int MaxRects = 100;

    public CreateHighlightRequestValidator()
    {
        RuleFor(r => r.Page).GreaterThanOrEqualTo(1);
        RuleFor(r => r.Color).Must(c => Highlight.Colors.Contains(c)).WithMessage("Cor inválida.");
        RuleFor(r => r.Quote).MaximumLength(Highlight.MaxQuoteLength);
        RuleFor(r => r.Note).MaximumLength(Highlight.MaxNoteLength);
        RuleFor(r => r.Rects).Must(r => r is null || r.Count <= MaxRects).WithMessage($"Trecho grande demais (máximo de {MaxRects} linhas).");
        RuleForEach(r => r.Rects).Must(r => r.X >= 0 && r.Y >= 0 && r.W > 0 && r.H > 0 && r.X + r.W <= 1.0001 && r.Y + r.H <= 1.0001)
            .WithMessage("Posição do destaque fora da página.");
        RuleFor(r => r).Must(r => (r.Rects is { Count: > 0 }) || !string.IsNullOrWhiteSpace(r.Note))
            .WithName("note").WithMessage("Selecione um trecho ou escreva uma anotação.");
    }
}

public sealed class UpdateHighlightRequestValidator : AbstractValidator<UpdateHighlightRequest>
{
    public UpdateHighlightRequestValidator()
    {
        RuleFor(r => r.Color).Must(c => Highlight.Colors.Contains(c)).WithMessage("Cor inválida.");
        RuleFor(r => r.Note).MaximumLength(Highlight.MaxNoteLength);
    }
}
