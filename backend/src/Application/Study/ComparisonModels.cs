using AnaliseDocumentos.Domain.Study;
using FluentValidation;

namespace AnaliseDocumentos.Application.Study;

public sealed record CreateComparisonRequest(IReadOnlyList<Guid> DocumentIds, string? Instruction);

/// <summary>Documento da comparação; <see cref="Label"/> é o "D1", "D2"... usado nas referências.</summary>
public sealed record ComparisonDocumentResponse(Guid DocumentId, string Label, string? Title);

public sealed record ComparisonResponse(
    Guid Id,
    IReadOnlyList<ComparisonDocumentResponse> Documents,
    string? Instruction,
    string Status,
    string? Result,
    string? FailureReason,
    string? Model,
    string? PromptVersion,
    bool FromCache,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed class CreateComparisonRequestValidator : AbstractValidator<CreateComparisonRequest>
{
    public CreateComparisonRequestValidator()
    {
        RuleFor(r => r.DocumentIds).NotNull()
            .Must(ids => ids.Distinct().Count() is >= Comparison.MinDocuments and <= Comparison.MaxDocuments)
            .WithMessage($"Escolha de {Comparison.MinDocuments} a {Comparison.MaxDocuments} documentos diferentes.");
        RuleFor(r => r.Instruction).MaximumLength(Comparison.MaxInstructionLength);
    }
}
