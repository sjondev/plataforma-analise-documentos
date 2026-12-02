using System.ComponentModel.DataAnnotations;
using AnaliseDocumentos.Domain.Analysis;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>Situação de uma página no relatório de cobertura: nada é ignorado em silêncio.</summary>
public sealed record PageCoverage(
    int Number,
    string TextStatus,
    string TextSource,
    int WordCount,
    double? OcrConfidence,
    string? TextLimitation,
    string VisualStatus,
    string? VisualLimitation,
    IReadOnlyList<string> Elements);

public sealed record CoverageReport(
    Guid DocumentId,
    int PageCount,
    int PagesWithText,
    int PagesFromOcr,
    int PagesWithoutText,
    int PagesFailed,
    int PagesWithVisuals,
    int PagesVisualDone,
    int PagesVisualMissing,
    int ElementCount,
    string IndexStatus,
    int ChunkCount,
    string VisualStatus,
    string? VisualStatusReason,
    IReadOnlyList<PageCoverage> Pages);

public sealed record ElementResponse(
    Guid Id,
    int Page,
    ElementKind Kind,
    string? Title,
    string Explanation,
    IReadOnlyList<string> Facts,
    IReadOnlyList<string> Interpretation,
    bool HasApproximateValues,
    bool ContinuesFromPreviousPage,
    TableData? Table,
    ChartData? Chart,
    FormulaData? Formula,
    string Model,
    string PromptVersion);

public sealed record AiUsageSummary(decimal SpentThisMonthUsd, decimal MonthlyLimitUsd, long TokensThisMonth, int RequestsThisMonth);

public sealed record AiStatusResponse(bool Configured, string Provider, string? Model, string? Reason, AiUsageSummary Usage);

public sealed record CreateAnalysisRequest(
    AnalysisMode Mode,
    [MaxLength(DocumentAnalysis.MaxInstructionLength)] string? Instruction);

public sealed record AnalysisResponse(
    Guid Id,
    Guid DocumentId,
    AnalysisMode Mode,
    string? Instruction,
    AnalysisStatus Status,
    string? Result,
    string? FailureReason,
    string? Model,
    string? PromptVersion,
    bool FromCache,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);
