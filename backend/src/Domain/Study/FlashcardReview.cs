using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Study;

/// <summary>
/// Uma revisão de flashcard (registro que não muda). Guarda o histórico completo, que o próprio cartão não guarda:
/// o cartão só sabe a última revisão e o agendamento da próxima.
/// </summary>
public sealed class FlashcardReview : Entity, IOwnedResource
{
    private FlashcardReview()
    {
    }

    public FlashcardReview(Flashcard card, ReviewGrade grade, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(card);
        FlashcardId = card.Id;
        DocumentId = card.DocumentId;
        OwnerId = card.OwnerId;
        Grade = grade;
        ReviewedAt = now;
        IntervalDays = card.IntervalDays;
    }

    public Guid FlashcardId { get; private set; }

    /// <summary>Cópia do documento do cartão, para filtrar sem juntar tabelas.</summary>
    public Guid DocumentId { get; private set; }

    public Guid OwnerId { get; private set; }

    public ReviewGrade Grade { get; private set; }

    public DateTimeOffset ReviewedAt { get; private set; }

    /// <summary>Intervalo, em dias, agendado depois desta revisão.</summary>
    public int IntervalDays { get; private set; }

    /// <summary>Lembrou da resposta (qualquer nota menos "de novo").</summary>
    public bool Remembered => Grade != ReviewGrade.Again;
}
