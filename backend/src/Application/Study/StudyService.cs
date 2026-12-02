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
        await db.SaveChangesAsync(ct);
        return ToResponse(card, now);
    }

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
