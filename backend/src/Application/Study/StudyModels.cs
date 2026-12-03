using System.ComponentModel;
using AnaliseDocumentos.Domain.Study;
using FluentValidation;

namespace AnaliseDocumentos.Application.Study;

/// <summary>Gera flashcards ou um questionário do documento (worker de IA).</summary>
public sealed record RunStudyGeneration(Guid GenerationId, Guid OwnerId);

/// <summary>Compara documentos (worker de IA).</summary>
public sealed record RunComparison(Guid ComparisonId, Guid OwnerId);

/// <summary>Andamento de geração de estudo ou comparação. Repassado ao dono pelo SignalR ("studyProgress").</summary>
public sealed record StudyJobChanged(Guid JobId, string Kind, Guid? DocumentId, Guid OwnerId, string Status, int Percent, string? Step);

public sealed record CreateStudyGenerationRequest(StudyGenerationKind Kind, int Count, string? Topic);

public sealed record StudyGenerationResponse(
    Guid Id,
    Guid DocumentId,
    StudyGenerationKind Kind,
    int Count,
    string? Topic,
    string Status,
    int Created,
    Guid? QuizId,
    string? FailureReason,
    string? Model,
    string? PromptVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record FlashcardRequest(string Front, string Back, int? Page, string? Topic);

public sealed record ReviewRequest(ReviewGrade Grade);

public sealed record FlashcardResponse(
    Guid Id,
    Guid DocumentId,
    string Front,
    string Back,
    int? Page,
    string? Topic,
    FlashcardSource Source,
    int Repetitions,
    int IntervalDays,
    DateTimeOffset DueAt,
    DateTimeOffset? LastReviewedAt,
    int ReviewCount,
    int LapseCount,
    bool IsDue,
    DateTimeOffset CreatedAt);

/// <summary>Cartões para revisar agora (vencidos), mais os totais para a tela de revisão.</summary>
public sealed record DueFlashcardsResponse(IReadOnlyList<FlashcardDueItem> Cards, int DueCount, int TotalCount, DateTimeOffset? NextDueAt);

/// <summary>Revisões no período: quantas, quantas lembrou, por nota, por dia e dias seguidos estudando.</summary>
public sealed record ReviewStatsResponse(
    int Days,
    int TotalReviews,
    int Remembered,
    int? RememberedPercent,
    int CardsReviewed,
    int StreakDays,
    IReadOnlyDictionary<ReviewGrade, int> ByGrade,
    IReadOnlyList<ReviewDayStats> PerDay);

public sealed record ReviewDayStats(DateOnly Day, int Reviews, int Remembered);

public sealed record FlashcardReviewResponse(ReviewGrade Grade, DateTimeOffset ReviewedAt, int IntervalDays);

public sealed record FlashcardDueItem(FlashcardResponse Card, string DocumentTitle);

public sealed record QuizSummaryResponse(
    Guid Id,
    Guid DocumentId,
    string Title,
    string? Topic,
    int QuestionCount,
    int Attempts,
    int? BestCorrect,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset CreatedAt);

/// <summary>Questão sem a resposta certa (que só vem na correção).</summary>
public sealed record QuizQuestionResponse(Guid Id, int Ordinal, QuestionKind Kind, string Prompt, IReadOnlyList<string> Options);

public sealed record QuizResponse(Guid Id, Guid DocumentId, string Title, string? Topic, IReadOnlyList<QuizQuestionResponse> Questions, string Model, string PromptVersion, DateTimeOffset CreatedAt);

/// <summary>Respostas na ordem das questões (índice da alternativa; null = em branco).</summary>
public sealed record SubmitQuizRequest(IReadOnlyList<int?> Answers);

public sealed record QuestionCorrection(Guid QuestionId, int Ordinal, string Prompt, IReadOnlyList<string> Options, int? Chosen, int CorrectOption, bool IsCorrect, string Explanation, int? Page);

public sealed record QuizAttemptResponse(Guid Id, Guid QuizId, int Correct, int Total, int Percent, DateTimeOffset CompletedAt, IReadOnlyList<QuestionCorrection> Questions);

public sealed record QuizAttemptSummary(Guid Id, int Correct, int Total, int Percent, DateTimeOffset CompletedAt);

public sealed class CreateStudyGenerationRequestValidator : AbstractValidator<CreateStudyGenerationRequest>
{
    public CreateStudyGenerationRequestValidator()
    {
        RuleFor(r => r.Kind).IsInEnum();
        RuleFor(r => r.Count).InclusiveBetween(StudyGeneration.MinCount, StudyGeneration.MaxCount)
            .WithMessage($"Peça entre {StudyGeneration.MinCount} e {StudyGeneration.MaxCount} itens.");
        RuleFor(r => r.Topic).MaximumLength(StudyGeneration.MaxTopicLength);
    }
}

public sealed class FlashcardRequestValidator : AbstractValidator<FlashcardRequest>
{
    public FlashcardRequestValidator()
    {
        RuleFor(r => r.Front).NotEmpty().WithMessage("Escreva a pergunta.").MaximumLength(Flashcard.MaxFrontLength);
        RuleFor(r => r.Back).NotEmpty().WithMessage("Escreva a resposta.").MaximumLength(Flashcard.MaxBackLength);
        RuleFor(r => r.Page).GreaterThanOrEqualTo(1).When(r => r.Page is not null);
        RuleFor(r => r.Topic).MaximumLength(Flashcard.MaxTopicLength);
    }
}

public sealed class ReviewRequestValidator : AbstractValidator<ReviewRequest>
{
    public ReviewRequestValidator() => RuleFor(r => r.Grade).IsInEnum();
}

public sealed class SubmitQuizRequestValidator : AbstractValidator<SubmitQuizRequest>
{
    public SubmitQuizRequestValidator()
    {
        RuleFor(r => r.Answers).NotNull().Must(a => a.Count <= StudyGeneration.MaxCount);
        RuleForEach(r => r.Answers).Must(a => a is null or >= 0 and < 6).WithMessage("Alternativa inválida.");
    }
}

// Formatos que a IA devolve (JSON validado contra estes tipos).
public sealed class FlashcardSet
{
    [Description("Flashcards criados a partir do documento.")]
    public List<FlashcardDraft> Cards { get; set; } = [];
}

public sealed class FlashcardDraft
{
    public string Front { get; set; } = string.Empty;

    public string Back { get; set; } = string.Empty;

    [Description("Página de onde veio a resposta.")]
    public int? Page { get; set; }

    public string? Topic { get; set; }
}

public sealed class QuizDraft
{
    public string Title { get; set; } = string.Empty;

    public List<QuestionDraft> Questions { get; set; } = [];
}

public sealed class QuestionDraft
{
    public QuestionKind Kind { get; set; }

    public string Prompt { get; set; } = string.Empty;

    public List<string> Options { get; set; } = [];

    [Description("Índice (a partir de 0) da alternativa correta.")]
    public int CorrectOption { get; set; }

    public string Explanation { get; set; } = string.Empty;

    [Description("Página onde está a resposta.")]
    public int? Page { get; set; }
}
