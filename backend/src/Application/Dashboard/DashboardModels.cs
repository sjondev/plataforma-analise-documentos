namespace AnaliseDocumentos.Application.Dashboard;

public enum ActivityKind
{
    /// <summary>Leitura: até onde a pessoa chegou num documento.</summary>
    Reading,
    Analysis,
    Chat,
    FlashcardsCreated,
    FlashcardsReviewed,
    Quiz,
    Comparison,
    Highlights,
}

/// <summary>
/// Item do histórico. <see cref="TargetId"/> aponta para o que abrir (análise, conversa, questionário, comparação);
/// <see cref="Page"/> é a página para continuar a leitura.
/// </summary>
public sealed record ActivityItem(
    ActivityKind Kind,
    DateTimeOffset At,
    string Description,
    Guid? DocumentId,
    string? DocumentTitle,
    Guid? TargetId,
    int? Page,
    int? Count);

public sealed record HistoryResponse(IReadOnlyList<ActivityItem> Items, DateTimeOffset? NextBefore);

public sealed record StatusCount(string Status, int Count);

public sealed record ReadingItem(Guid DocumentId, string Title, int CurrentPage, int PageCount, int MaxPageReached, int Percent, DateTimeOffset UpdatedAt);

public sealed record StudyTotals(int Flashcards, int FlashcardsDue, int FlashcardsReviewedLast7Days, int Quizzes, int QuizAttemptsLast30Days, int? AverageQuizPercentLast30Days, int Highlights);

public sealed record AiTotals(bool Configured, decimal SpentThisMonthUsd, decimal MonthlyLimitUsd, int AnalysesDone, int Comparisons, int Conversations);

public sealed record DashboardResponse(
    int TotalDocuments,
    IReadOnlyList<StatusCount> ByStatus,
    int Favorites,
    long StorageBytes,
    long TotalPages,
    IReadOnlyList<ReadingItem> Reading,
    StudyTotals Study,
    AiTotals Ai,
    IReadOnlyList<ActivityItem> RecentActivity);
