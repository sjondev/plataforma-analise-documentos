using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Study;

public enum QuestionKind
{
    MultipleChoice,
    TrueFalse,
}

/// <summary>Questionário gerado a partir de um documento. As respostas certas só são mostradas depois de responder.</summary>
public sealed class Quiz : Entity, IOwnedResource
{
    public const int MaxTitleLength = 200;

    private readonly List<QuizQuestion> _questions = [];

    private Quiz()
    {
    }

    public Quiz(Guid documentId, Guid ownerId, string title, string? topic, string model, string promptVersion, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        DocumentId = documentId;
        OwnerId = ownerId;
        Title = title.Trim().Length <= MaxTitleLength ? title.Trim() : title.Trim()[..MaxTitleLength];
        Topic = topic;
        Model = model;
        PromptVersion = promptVersion;
        CreatedAt = now;
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string? Topic { get; private set; }

    public string Model { get; private set; } = string.Empty;

    public string PromptVersion { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<QuizQuestion> Questions => _questions;

    public void AddQuestion(QuestionKind kind, string prompt, IReadOnlyList<string> options, int correctOption, string explanation, int? page)
    {
        _questions.Add(new QuizQuestion(Id, _questions.Count + 1, kind, prompt, options, correctOption, explanation, page));
    }
}

public sealed class QuizQuestion : Entity
{
    public const int MaxPromptLength = 1000;
    public const int MaxOptionLength = 400;
    public const int MaxExplanationLength = 2000;

    private QuizQuestion()
    {
    }

    internal QuizQuestion(Guid quizId, int ordinal, QuestionKind kind, string prompt, IReadOnlyList<string> options, int correctOption, string explanation, int? page)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);
        var expected = kind == QuestionKind.TrueFalse ? 2 : options.Count;
        if (options.Count < 2 || options.Count > 6 || options.Count != expected || options.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Questão com alternativas inválidas.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(correctOption);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(correctOption, options.Count);
        QuizId = quizId;
        Ordinal = ordinal;
        Kind = kind;
        Prompt = Clip(prompt, MaxPromptLength);
        OptionsJson = System.Text.Json.JsonSerializer.Serialize(options.Select(o => Clip(o, MaxOptionLength)).ToList());
        CorrectOption = correctOption;
        Explanation = Clip(explanation, MaxExplanationLength);
        Page = page is >= 1 ? page : null;
    }

    public Guid QuizId { get; private set; }

    public int Ordinal { get; private set; }

    public QuestionKind Kind { get; private set; }

    public string Prompt { get; private set; } = string.Empty;

    public string OptionsJson { get; private set; } = "[]";

    public int CorrectOption { get; private set; }

    public string Explanation { get; private set; } = string.Empty;

    public int? Page { get; private set; }

    public IReadOnlyList<string> Options => System.Text.Json.JsonSerializer.Deserialize<List<string>>(OptionsJson) ?? [];

    private static string Clip(string value, int max)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}

/// <summary>Uma tentativa de responder o questionário. Respostas e nota ficam salvas para o histórico de estudos.</summary>
public sealed class QuizAttempt : Entity, IOwnedResource
{
    private QuizAttempt()
    {
    }

    public QuizAttempt(Guid quizId, Guid documentId, Guid ownerId, IReadOnlyList<int?> answers, int correct, int total, DateTimeOffset now)
    {
        QuizId = quizId;
        DocumentId = documentId;
        OwnerId = ownerId;
        AnswersJson = System.Text.Json.JsonSerializer.Serialize(answers);
        Correct = correct;
        Total = total;
        CompletedAt = now;
    }

    public Guid QuizId { get; private set; }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    /// <summary>Alternativa escolhida em cada questão (null = em branco), na ordem das questões.</summary>
    public string AnswersJson { get; private set; } = "[]";

    public int Correct { get; private set; }

    public int Total { get; private set; }

    public DateTimeOffset CompletedAt { get; private set; }

    public IReadOnlyList<int?> Answers => System.Text.Json.JsonSerializer.Deserialize<List<int?>>(AnswersJson) ?? [];
}
