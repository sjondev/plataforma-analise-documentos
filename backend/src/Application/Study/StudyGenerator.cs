using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Analysis;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using AnaliseDocumentos.Domain.Documents;
using AnaliseDocumentos.Domain.Study;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Study;

/// <summary>
/// Gera flashcards ou um questionário com a IA (worker de IA). O documento vai inteiro (ou resumido por partes, se for
/// longo). Itens que a IA devolve fora das regras (sem resposta, alternativa correta inexistente, página fora do
/// documento) são descartados ou corrigidos aqui, nunca mostrados como estão.
/// </summary>
public sealed class StudyGenerator(IAppDbContext db, IAiGateway ai, DocumentContentBuilder content, TimeProvider clock)
{
    public const int FlashcardsMaxTokens = 12000;
    public const int QuizMaxTokens = 16000;

    public async Task RunAsync(Guid generationId, Guid ownerId, Func<StudyGeneration, int, string, Task> onProgress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        var generation = await db.StudyGenerations.SingleOrDefaultAsync(g => g.Id == generationId && g.OwnerId == ownerId, ct);
        if (generation is null || generation.Status is AnalysisStatus.Done or AnalysisStatus.Failed)
        {
            return;
        }

        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == generation.DocumentId && d.OwnerId == ownerId, ct);
        if (document is null || document.Status != DocumentStatus.Ready)
        {
            await FailAsync(generation, "O documento não está pronto.", onProgress, ct);
            return;
        }

        generation.Start();
        await db.SaveChangesAsync(ct);
        await onProgress(generation, 2, "Preparando o documento");
        if (!ai.Status.Configured)
        {
            await FailAsync(generation, AiErrors.NotConfigured().Message, onProgress, ct);
            return;
        }

        try
        {
            var text = await content.BuildAsync(
                document,
                DocumentContentBuilder.DirectLimitChars,
                (fraction, step) => onProgress(generation, 5 + (int)(70 * fraction), step),
                ct);
            var pedido = $"\n\n<pedido>\nQuantidade: {generation.Count}\nAssunto: {(generation.Topic is null ? "o documento inteiro" : PromptSafety.Escape(generation.Topic))}\n</pedido>";
            var pageCount = document.PageCount ?? 0;
            if (generation.Kind == StudyGenerationKind.Flashcards)
            {
                await onProgress(generation, 80, "Criando os flashcards");
                var result = await ai.CompleteStructuredAsync<FlashcardSet>(
                    new AiRequest(ownerId, "flashcards", PromptLibrary.System(PromptLibrary.Flashcards), [new AiText(text + pedido)], FlashcardsMaxTokens, document.Id), ct);
                var now = clock.GetUtcNow();
                var created = 0;
                foreach (var draft in result.Value.Cards.Take(generation.Count))
                {
                    if (string.IsNullOrWhiteSpace(draft.Front) || string.IsNullOrWhiteSpace(draft.Back))
                    {
                        continue;
                    }

                    db.Flashcards.Add(new Flashcard(document.Id, ownerId, draft.Front, draft.Back, ValidPage(draft.Page, pageCount), draft.Topic ?? generation.Topic,
                        FlashcardSource.Ai, generation.Id, now));
                    created++;
                }

                if (created == 0)
                {
                    await FailAsync(generation, NothingCreated(generation), onProgress, ct);
                    return;
                }

                generation.Complete(created, null, result.Model, PromptLibrary.Flashcards.Id, now);
            }
            else
            {
                await onProgress(generation, 80, "Criando o questionário");
                var result = await ai.CompleteStructuredAsync<QuizDraft>(
                    new AiRequest(ownerId, "quiz", PromptLibrary.System(PromptLibrary.Quiz), [new AiText(text + pedido)], QuizMaxTokens, document.Id), ct);
                var title = string.IsNullOrWhiteSpace(result.Value.Title) ? $"Questionário: {document.Title}" : result.Value.Title;
                var quiz = new Quiz(document.Id, ownerId, title, generation.Topic, result.Model, PromptLibrary.Quiz.Id, clock.GetUtcNow());
                foreach (var q in result.Value.Questions.Take(generation.Count))
                {
                    var options = q.Kind == QuestionKind.TrueFalse ? ["Verdadeiro", "Falso"] : q.Options.Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
                    if (string.IsNullOrWhiteSpace(q.Prompt) || string.IsNullOrWhiteSpace(q.Explanation)
                        || options.Count is < 2 or > 6 || q.CorrectOption < 0 || q.CorrectOption >= options.Count
                        || (q.Kind == QuestionKind.MultipleChoice && options.Count != q.Options.Count))
                    {
                        continue;
                    }

                    quiz.AddQuestion(q.Kind, q.Prompt, options, q.CorrectOption, q.Explanation, ValidPage(q.Page, pageCount));
                }

                if (quiz.Questions.Count == 0)
                {
                    await FailAsync(generation, NothingCreated(generation), onProgress, ct);
                    return;
                }

                db.Quizzes.Add(quiz);
                generation.Complete(quiz.Questions.Count, quiz.Id, result.Model, PromptLibrary.Quiz.Id, clock.GetUtcNow());
            }

            await db.SaveChangesAsync(ct);
            await onProgress(generation, 100, "Pronto");
        }
        catch (Exception e) when (e is QuotaExceededException or ServiceUnavailableException or AiRefusedException or AiInvalidOutputException)
        {
            await FailAsync(generation, e.Message, onProgress, ct);
        }
    }

    private static int? ValidPage(int? page, int pageCount) => page is >= 1 && page <= pageCount ? page : null;

    private static string NothingCreated(StudyGeneration g) => g.Topic is null
        ? "A IA não encontrou conteúdo suficiente no documento para criar itens de estudo."
        : "A IA não encontrou esse assunto no documento. Tente outro assunto ou deixe em branco para usar o documento inteiro.";

    private async Task FailAsync(StudyGeneration generation, string reason, Func<StudyGeneration, int, string, Task> onProgress, CancellationToken ct)
    {
        generation.Fail(reason, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await onProgress(generation, 100, "Falhou");
    }
}
