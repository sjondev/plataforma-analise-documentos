using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Study;

public enum FlashcardSource
{
    Ai,
    Manual,
}

/// <summary>Como a pessoa se saiu ao lembrar a resposta.</summary>
public enum ReviewGrade
{
    /// <summary>Não lembrou: volta a aparecer hoje.</summary>
    Again,
    Hard,
    Good,
    Easy,
}

/// <summary>
/// Flashcard com revisão espaçada (algoritmo SM-2, o mesmo princípio do Anki): cada acerto aumenta o intervalo até a
/// próxima revisão; um erro faz o cartão voltar para o começo.
/// </summary>
public sealed class Flashcard : Entity, IOwnedResource
{
    public const int MaxFrontLength = 500;
    public const int MaxBackLength = 2000;
    public const int MaxTopicLength = 200;
    public const double MinEase = 1.3;

    private Flashcard()
    {
    }

    public Flashcard(Guid documentId, Guid ownerId, string front, string back, int? page, string? topic, FlashcardSource source, Guid? generationId, DateTimeOffset now)
    {
        DocumentId = documentId;
        OwnerId = ownerId;
        Source = source;
        GenerationId = generationId;
        CreatedAt = now;
        DueAt = now;
        Ease = 2.5;
        Edit(front, back, page, topic);
    }

    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public string Front { get; private set; } = string.Empty;

    public string Back { get; private set; } = string.Empty;

    /// <summary>Página de onde veio a informação (para abrir o PDF e conferir).</summary>
    public int? Page { get; private set; }

    public string? Topic { get; private set; }

    public FlashcardSource Source { get; private set; }

    public Guid? GenerationId { get; private set; }

    public int Repetitions { get; private set; }

    public int IntervalDays { get; private set; }

    public double Ease { get; private set; }

    public DateTimeOffset DueAt { get; private set; }

    public DateTimeOffset? LastReviewedAt { get; private set; }

    public int ReviewCount { get; private set; }

    public int LapseCount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void Edit(string front, string back, int? page, string? topic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(front);
        ArgumentException.ThrowIfNullOrWhiteSpace(back);
        if (page is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(page));
        }

        Front = Clip(front, MaxFrontLength)!;
        Back = Clip(back, MaxBackLength)!;
        Page = page;
        Topic = Clip(topic, MaxTopicLength);
    }

    /// <summary>Registra uma revisão e agenda a próxima (SM-2).</summary>
    public void Review(ReviewGrade grade, DateTimeOffset now)
    {
        // Notas do SM-2: 0–5. Again = 1, Hard = 3, Good = 4, Easy = 5.
        var quality = grade switch
        {
            ReviewGrade.Again => 1,
            ReviewGrade.Hard => 3,
            ReviewGrade.Good => 4,
            ReviewGrade.Easy => 5,
            _ => throw new ArgumentOutOfRangeException(nameof(grade)),
        };

        ReviewCount++;
        LastReviewedAt = now;
        if (quality < 3)
        {
            Repetitions = 0;
            IntervalDays = 0;
            LapseCount++;
            DueAt = now.AddMinutes(10);
        }
        else
        {
            Repetitions++;
            IntervalDays = Repetitions switch
            {
                1 => grade == ReviewGrade.Easy ? 4 : 1,
                2 => grade == ReviewGrade.Hard ? 3 : 6,
                _ => (int)Math.Round(IntervalDays * (grade == ReviewGrade.Hard ? 1.2 : Ease) * (grade == ReviewGrade.Easy ? 1.3 : 1)),
            };
            IntervalDays = Math.Max(1, IntervalDays);
            DueAt = now.AddDays(IntervalDays);
        }

        Ease = Math.Max(MinEase, Ease + (0.1 - ((5 - quality) * (0.08 + ((5 - quality) * 0.02)))));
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
