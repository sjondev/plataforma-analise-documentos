using AnaliseDocumentos.Api.Security;
using AnaliseDocumentos.Application.Study;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnaliseDocumentos.Api.Controllers.V1;

/// <summary>Flashcards com revisão espaçada e questionários com correção (gerados pela IA ou criados à mão).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class StudyController(StudyService study) : ControllerBase
{
    /// <summary>
    /// Pede à IA flashcards (kind=Flashcards) ou um questionário (kind=Quiz) com count itens (3 a 40), opcionalmente sobre
    /// um assunto. Roda em segundo plano; o andamento chega pelo SignalR (studyProgress).
    /// </summary>
    [HttpPost("documents/{documentId:guid}/study/generations")]
    [EnableRateLimiting(HttpSecuritySetup.AiRateLimit)]
    [ProducesResponseType<StudyGenerationResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<StudyGenerationResponse>> Generate(Guid documentId, CreateStudyGenerationRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status202Accepted, await study.RequestGenerationAsync(documentId, request, ct));

    /// <summary>Pedidos de geração do documento (situação, quantos itens saíram, motivo de falha).</summary>
    [HttpGet("documents/{documentId:guid}/study/generations")]
    [ProducesResponseType<IReadOnlyList<StudyGenerationResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<StudyGenerationResponse>>> Generations(Guid documentId, CancellationToken ct) =>
        Ok(await study.ListGenerationsAsync(documentId, ct));

    /// <summary>Todos os flashcards do documento, com a próxima revisão de cada um.</summary>
    [HttpGet("documents/{documentId:guid}/flashcards")]
    [ProducesResponseType<IReadOnlyList<FlashcardResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FlashcardResponse>>> Flashcards(Guid documentId, CancellationToken ct) =>
        Ok(await study.ListFlashcardsAsync(documentId, ct));

    /// <summary>Cria um flashcard à mão.</summary>
    [HttpPost("documents/{documentId:guid}/flashcards")]
    [ProducesResponseType<FlashcardResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FlashcardResponse>> CreateFlashcard(Guid documentId, FlashcardRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await study.CreateFlashcardAsync(documentId, request, ct));

    /// <summary>Edita pergunta, resposta, página ou assunto (a agenda de revisão continua a mesma).</summary>
    [HttpPut("documents/{documentId:guid}/flashcards/{id:guid}")]
    [ProducesResponseType<FlashcardResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<FlashcardResponse>> UpdateFlashcard(Guid documentId, Guid id, FlashcardRequest request, CancellationToken ct) =>
        Ok(await study.UpdateFlashcardAsync(documentId, id, request, ct));

    [HttpDelete("documents/{documentId:guid}/flashcards/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteFlashcard(Guid documentId, Guid id, CancellationToken ct)
    {
        await study.DeleteFlashcardAsync(documentId, id, ct);
        return NoContent();
    }

    /// <summary>Flashcards para revisar agora (de todos os documentos ou de um), os mais atrasados primeiro.</summary>
    [HttpGet("flashcards/due")]
    [ProducesResponseType<DueFlashcardsResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DueFlashcardsResponse>> Due([FromQuery] Guid? documentId, [FromQuery] int limit = 50, CancellationToken ct = default) =>
        Ok(await study.DueAsync(documentId, limit, ct));

    /// <summary>
    /// Registra a revisão: Again (não lembrou, volta em 10 min), Hard, Good ou Easy. Devolve a próxima data (SM-2).
    /// </summary>
    [HttpPost("flashcards/{id:guid}/review")]
    [ProducesResponseType<FlashcardResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<FlashcardResponse>> Review(Guid id, ReviewRequest request, CancellationToken ct) =>
        Ok(await study.ReviewAsync(id, request, ct));

    /// <summary>
    /// Estatística das revisões nos últimos dias (1 a 365, padrão 30): total, quantas lembrou, por nota, por dia
    /// (horário de Brasília) e dias seguidos. Sem documentId, soma todos os documentos.
    /// </summary>
    [HttpGet("flashcards/stats")]
    [ProducesResponseType<ReviewStatsResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ReviewStatsResponse>> ReviewStats([FromQuery] Guid? documentId, [FromQuery] int days = 30, CancellationToken ct = default) =>
        Ok(await study.ReviewStatsAsync(documentId, days, ct));

    /// <summary>Todas as revisões de um flashcard, da mais recente para a mais antiga.</summary>
    [HttpGet("flashcards/{id:guid}/reviews")]
    [ProducesResponseType<IReadOnlyList<FlashcardReviewResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FlashcardReviewResponse>>> CardReviews(Guid id, CancellationToken ct) =>
        Ok(await study.CardReviewsAsync(id, ct));

    /// <summary>Questionários do documento, com tentativas e melhor resultado.</summary>
    [HttpGet("documents/{documentId:guid}/quizzes")]
    [ProducesResponseType<IReadOnlyList<QuizSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<QuizSummaryResponse>>> Quizzes(Guid documentId, CancellationToken ct) =>
        Ok(await study.ListQuizzesAsync(documentId, ct));

    /// <summary>Questões para responder (sem a alternativa certa nem a explicação).</summary>
    [HttpGet("quizzes/{quizId:guid}")]
    [ProducesResponseType<QuizResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<QuizResponse>> Quiz(Guid quizId, CancellationToken ct) => Ok(await study.GetQuizAsync(quizId, ct));

    /// <summary>Envia as respostas e recebe a correção: certa/errada, alternativa correta, explicação e página de cada questão.</summary>
    [HttpPost("quizzes/{quizId:guid}/attempts")]
    [ProducesResponseType<QuizAttemptResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<QuizAttemptResponse>> Submit(Guid quizId, SubmitQuizRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await study.SubmitAsync(quizId, request, ct));

    /// <summary>Tentativas anteriores (nota e data).</summary>
    [HttpGet("quizzes/{quizId:guid}/attempts")]
    [ProducesResponseType<IReadOnlyList<QuizAttemptSummary>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<QuizAttemptSummary>>> Attempts(Guid quizId, CancellationToken ct) =>
        Ok(await study.ListAttemptsAsync(quizId, ct));

    [HttpDelete("quizzes/{quizId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteQuiz(Guid quizId, CancellationToken ct)
    {
        await study.DeleteQuizAsync(quizId, ct);
        return NoContent();
    }
}
