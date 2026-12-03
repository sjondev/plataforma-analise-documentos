using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Messaging;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Application.Documents;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Study;

/// <summary>Flashcards com revisão espaçada e questionários com correção. A geração pela IA roda no worker.</summary>
public sealed class StudyService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IAiGateway ai,
    IAiBudget budget,
    IMessagePublisher publisher,
    TimeProvider clock)
{
    public const int MaxFlashcardsPerDocument = 1000;

    public async Task<StudyGenerationResponse> RequestGenerationAsync(Guid documentId, CreateStudyGenerationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct)
            ?? throw DocumentErrors.NotFound();
        if (document.Status != DocumentStatus.Ready)
        {
            throw new ConflictException("O documento ainda está sendo processado.");
        }

        if (!ai.Status.Configured)
        {
            throw AiErrors.NotConfigured();
        }

        await budget.EnsureAvailableAsync(ownerId, ct);
        if (await db.StudyGenerations.AnyAsync(g => g.DocumentId == documentId && g.Kind == request.Kind
                && (g.Status == AnalysisStatus.Queued || g.Status == AnalysisStatus.Running), ct))
        {
            throw new ConflictException(request.Kind == StudyGenerationKind.Flashcards
                ? "Os flashcards deste documento já estão sendo criados. Aguarde terminar."
                : "Um questionário deste documento já está sendo criado. Aguarde terminar.");
        }

        if (request.Kind == StudyGenerationKind.Flashcards
            && await db.Flashcards.CountAsync(f => f.DocumentId == documentId, ct) + request.Count > MaxFlashcardsPerDocument)
        {
            throw new ConflictException($"Este documento chegaria a mais de {MaxFlashcardsPerDocument} flashcards. Apague alguns antes.");
        }

        var generation = new StudyGeneration(documentId, ownerId, request.Kind, request.Count, request.Topic, clock.GetUtcNow());
        db.StudyGenerations.Add(generation);
        await publisher.PublishAsync(new RunStudyGeneration(generation.Id, ownerId), ct);
        await db.SaveChangesAsync(ct);
        return ToResponse(generation);
    }

    public async Task<IReadOnlyList<StudyGenerationResponse>> ListGenerationsAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureDocumentAsync(documentId, ownerId, ct);
        var rows = await db.StudyGenerations.AsNoTracking().Where(g => g.DocumentId == documentId && g.OwnerId == ownerId)
            .OrderByDescending(g => g.CreatedAt).Take(30).ToListAsync(ct);
        return rows.Select(ToResponse).ToList();
    }

    public async Task<IReadOnlyList<FlashcardResponse>> ListFlashcardsAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureDocumentAsync(documentId, ownerId, ct);
        var now = clock.GetUtcNow();
        var rows = await db.Flashcards.AsNoTracking().Where(f => f.DocumentId == documentId && f.OwnerId == ownerId)
            .OrderBy(f => f.Topic).ThenBy(f => f.Page).ThenBy(f => f.CreatedAt).Take(MaxFlashcardsPerDocument).ToListAsync(ct);
        return rows.Select(f => ToResponse(f, now)).ToList();
    }

    public async Task<FlashcardResponse> CreateFlashcardAsync(Guid documentId, FlashcardRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ownerId = currentUser.RequiredId;
        await EnsureDocumentAsync(documentId, ownerId, ct);
        if (await db.Flashcards.CountAsync(f => f.DocumentId == documentId, ct) >= MaxFlashcardsPerDocument)
        {
            throw new ConflictException($"Este documento já tem {MaxFlashcardsPerDocument} flashcards.");
        }

        var now = clock.GetUtcNow();
        var card = new Flashcard(documentId, ownerId, request.Front, request.Back, request.Page, request.Topic, FlashcardSource.Manual, null, now);
        db.Flashcards.Add(card);
        await db.SaveChangesAsync(ct);
        return ToResponse(card, now);
    }

    public async Task<FlashcardResponse> UpdateFlashcardAsync(Guid documentId, Guid id, FlashcardRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var card = await FindCardAsync(id, ct);
        if (card.DocumentId != documentId)
        {
            throw CardNotFound();
        }

        card.Edit(request.Front, request.Back, request.Page, request.Topic);
        await db.SaveChangesAsync(ct);
        return ToResponse(card, clock.GetUtcNow());
    }

    public async Task DeleteFlashcardAsync(Guid documentId, Guid id, CancellationToken ct)
    {
        var card = await FindCardAsync(id, ct);
        if (card.DocumentId != documentId)
        {
            throw CardNotFound();
        }

        db.Flashcards.Remove(card);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Cartões vencidos (de todos os documentos ou de um só), os mais atrasados primeiro.</summary>
    public async Task<DueFlashcardsResponse> DueAsync(Guid? documentId, int limit, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var now = clock.GetUtcNow();
        var cards = db.Flashcards.AsNoTracking().Where(f => f.OwnerId == ownerId);
        if (documentId is not null)
        {
            await EnsureDocumentAsync(documentId.Value, ownerId, ct);
            cards = cards.Where(f => f.DocumentId == documentId);
        }

        var due = await cards.Where(f => f.DueAt <= now).OrderBy(f => f.DueAt).ThenBy(f => f.Id).Take(Math.Clamp(limit, 1, 200))
            .Join(db.Documents, f => f.DocumentId, d => d.Id, (f, d) => new { Card = f, d.Title })
            .ToListAsync(ct);
        var dueCount = await cards.CountAsync(f => f.DueAt <= now, ct);
        var total = await cards.CountAsync(ct);
        var next = await cards.Where(f => f.DueAt > now).OrderBy(f => f.DueAt).Select(f => (DateTimeOffset?)f.DueAt).FirstOrDefaultAsync(ct);
        return new DueFlashcardsResponse(due.Select(x => new FlashcardDueItem(ToResponse(x.Card, now), x.Title)).ToList(), dueCount, total, next);
    }

    public async Task<FlashcardResponse> ReviewAsync(Guid id, ReviewRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var card = await FindCardAsync(id, ct);
        var now = clock.GetUtcNow();
        card.Review(request.Grade, now);
        db.FlashcardReviews.Add(new FlashcardReview(card, request.Grade, now));
        await db.SaveChangesAsync(ct);
        return ToResponse(card, now);
    }

    /// <summary>
    /// Estatística das revisões (de todos os documentos ou de um) nos últimos <paramref name="days"/> dias, a partir do
    /// registro de cada revisão. Os dias seguem o horário de Brasília.
    /// </summary>
    public async Task<ReviewStatsResponse> ReviewStatsAsync(Guid? documentId, int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, MaxStatsDays);
        var ownerId = currentUser.RequiredId;
        if (documentId is { } docId)
        {
            await EnsureDocumentAsync(docId, ownerId, ct);
        }

        var now = clock.GetUtcNow();
        var today = BrasiliaDay(now);
        var since = new DateTimeOffset(today.AddDays(1 - days).ToDateTime(TimeOnly.MinValue), BrasiliaOffset);
        var reviews = db.FlashcardReviews.AsNoTracking().Where(r => r.OwnerId == ownerId && r.ReviewedAt >= since);
        if (documentId is { } id)
        {
            reviews = reviews.Where(r => r.DocumentId == id);
        }

        var rows = await reviews.Select(r => new { r.FlashcardId, r.Grade, r.ReviewedAt }).ToListAsync(ct);
        var perDay = rows.GroupBy(r => BrasiliaDay(r.ReviewedAt))
            .OrderBy(g => g.Key)
            .Select(g => new ReviewDayStats(g.Key, g.Count(), g.Count(r => r.Grade != ReviewGrade.Again)))
            .ToList();
        var byGrade = Enum.GetValues<ReviewGrade>().ToDictionary(g => g, g => rows.Count(r => r.Grade == g));
        var remembered = rows.Count(r => r.Grade != ReviewGrade.Again);

        // Sequência de dias seguidos com revisão, terminando hoje (ou ontem, se ainda não revisou hoje).
        var reviewedDays = perDay.Select(d => d.Day).ToHashSet();
        var cursor = reviewedDays.Contains(today) ? today : today.AddDays(-1);
        var streak = 0;
        while (reviewedDays.Contains(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }

        return new ReviewStatsResponse(
            days,
            rows.Count,
            remembered,
            rows.Count == 0 ? null : (int)Math.Round(remembered * 100.0 / rows.Count),
            rows.Select(r => r.FlashcardId).Distinct().Count(),
            streak,
            byGrade,
            perDay);
    }

    /// <summary>Revisões de um cartão, da mais recente para a mais antiga.</summary>
    public async Task<IReadOnlyList<FlashcardReviewResponse>> CardReviewsAsync(Guid id, CancellationToken ct)
    {
        var card = await FindCardAsync(id, ct);
        return await db.FlashcardReviews.AsNoTracking().Where(r => r.FlashcardId == card.Id)
            .OrderByDescending(r => r.ReviewedAt)
            .Select(r => new FlashcardReviewResponse(r.Grade, r.ReviewedAt, r.IntervalDays))
            .ToListAsync(ct);
    }

    public const int MaxStatsDays = 365;

    private static readonly TimeSpan BrasiliaOffset = TimeSpan.FromHours(-3);

    private static DateOnly BrasiliaDay(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(BrasiliaOffset).DateTime);

    public async Task<IReadOnlyList<QuizSummaryResponse>> ListQuizzesAsync(Guid documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        await EnsureDocumentAsync(documentId, ownerId, ct);
        return await db.Quizzes.AsNoTracking().Where(q => q.DocumentId == documentId && q.OwnerId == ownerId)
            .OrderByDescending(q => q.CreatedAt)
            .Select(q => new QuizSummaryResponse(
                q.Id,
                q.DocumentId,
                q.Title,
                q.Topic,
                q.Questions.Count,
                db.QuizAttempts.Count(a => a.QuizId == q.Id),
                db.QuizAttempts.Where(a => a.QuizId == q.Id).Max(a => (int?)a.Correct),
                db.QuizAttempts.Where(a => a.QuizId == q.Id).Max(a => (DateTimeOffset?)a.CompletedAt),
                q.CreatedAt))
            .Take(100)
            .ToListAsync(ct);
    }

    public async Task<QuizResponse> GetQuizAsync(Guid quizId, CancellationToken ct)
    {
        var quiz = await FindQuizAsync(quizId, ct);
        return new QuizResponse(
            quiz.Id,
            quiz.DocumentId,
            quiz.Title,
            quiz.Topic,
            quiz.Questions.OrderBy(q => q.Ordinal).Select(q => new QuizQuestionResponse(q.Id, q.Ordinal, q.Kind, q.Prompt, q.Options)).ToList(),
            quiz.Model,
            quiz.PromptVersion,
            quiz.CreatedAt);
    }

    /// <summary>Corrige no servidor: as respostas certas e as explicações só saem depois do envio.</summary>
    public async Task<QuizAttemptResponse> SubmitAsync(Guid quizId, SubmitQuizRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var quiz = await FindQuizAsync(quizId, ct);
        var questions = quiz.Questions.OrderBy(q => q.Ordinal).ToList();
        if (request.Answers.Count != questions.Count)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]>
            {
                ["answers"] = [$"Envie uma resposta (ou null) para cada uma das {questions.Count} questões."],
            });
        }

        var corrections = questions.Select((q, i) =>
        {
            var chosen = request.Answers[i];
            if (chosen is not null && chosen >= q.Options.Count)
            {
                chosen = null;
            }

            return new QuestionCorrection(q.Id, q.Ordinal, q.Prompt, q.Options, chosen, q.CorrectOption, chosen == q.CorrectOption, q.Explanation, q.Page);
        }).ToList();
        var correct = corrections.Count(c => c.IsCorrect);
        var attempt = new QuizAttempt(quiz.Id, quiz.DocumentId, quiz.OwnerId, corrections.Select(c => c.Chosen).ToList(), correct, questions.Count, clock.GetUtcNow());
        db.QuizAttempts.Add(attempt);
        await db.SaveChangesAsync(ct);
        return new QuizAttemptResponse(attempt.Id, quiz.Id, correct, questions.Count, Percent(correct, questions.Count), attempt.CompletedAt, corrections);
    }

    public async Task<IReadOnlyList<QuizAttemptSummary>> ListAttemptsAsync(Guid quizId, CancellationToken ct)
    {
        var quiz = await FindQuizAsync(quizId, ct);
        var rows = await db.QuizAttempts.AsNoTracking().Where(a => a.QuizId == quiz.Id && a.OwnerId == quiz.OwnerId)
            .OrderByDescending(a => a.CompletedAt).Take(50).ToListAsync(ct);
        return rows.Select(a => new QuizAttemptSummary(a.Id, a.Correct, a.Total, Percent(a.Correct, a.Total), a.CompletedAt)).ToList();
    }

    public async Task DeleteQuizAsync(Guid quizId, CancellationToken ct)
    {
        var quiz = await FindQuizAsync(quizId, ct);
        db.Quizzes.Remove(quiz);
        await db.SaveChangesAsync(ct);
    }

    internal static FlashcardResponse ToResponse(Flashcard f, DateTimeOffset now) => new(
        f.Id, f.DocumentId, f.Front, f.Back, f.Page, f.Topic, f.Source, f.Repetitions, f.IntervalDays, f.DueAt, f.LastReviewedAt,
        f.ReviewCount, f.LapseCount, f.DueAt <= now, f.CreatedAt);

    internal static StudyGenerationResponse ToResponse(StudyGeneration g) => new(
        g.Id, g.DocumentId, g.Kind, g.Count, g.Topic, g.Status.ToString(), g.Created, g.QuizId, g.FailureReason, g.Model, g.PromptVersion, g.CreatedAt, g.CompletedAt);

    private static int Percent(int correct, int total) => total == 0 ? 0 : (int)Math.Round(correct * 100.0 / total);

    private static NotFoundException CardNotFound() => new("Flashcard não encontrado.");

    private async Task<Flashcard> FindCardAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Flashcards.SingleOrDefaultAsync(f => f.Id == id && f.OwnerId == ownerId, ct) ?? throw CardNotFound();
    }

    private async Task<Quiz> FindQuizAsync(Guid id, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        return await db.Quizzes.Include(q => q.Questions).SingleOrDefaultAsync(q => q.Id == id && q.OwnerId == ownerId, ct)
            ?? throw new NotFoundException("Questionário não encontrado.");
    }

    private async Task EnsureDocumentAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == documentId && d.OwnerId == ownerId, ct))
        {
            throw DocumentErrors.NotFound();
        }
    }
}
