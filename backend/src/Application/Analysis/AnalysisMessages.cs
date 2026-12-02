namespace AnaliseDocumentos.Application.Analysis;

/// <summary>Divide o documento em trechos, gera os vetores e grava no índice (worker de PDF, sem internet).</summary>
public sealed record IndexDocument(Guid DocumentId, Guid OwnerId);

/// <summary>Analisa gráficos, tabelas e diagramas das páginas pendentes (worker de IA).</summary>
public sealed record AnalyzeDocumentVisuals(Guid DocumentId, Guid OwnerId);

/// <summary>Executa um pedido de análise (resumo, análise técnica etc.) no worker de IA.</summary>
public sealed record RunDocumentAnalysis(Guid AnalysisId, Guid OwnerId);

/// <summary>Remove os vetores de um documento apagado.</summary>
public sealed record DeleteDocumentIndex(Guid DocumentId, Guid OwnerId);

/// <summary>Mudança no índice ou na análise visual. Repassado ao dono pelo SignalR ("documentInsights").</summary>
public sealed record DocumentInsightsChanged(
    Guid DocumentId,
    Guid OwnerId,
    string IndexStatus,
    string VisualStatus,
    int VisualPagesDone,
    int VisualPagesTotal,
    string? Message);

/// <summary>Andamento de uma análise. Repassado ao dono pelo SignalR ("analysisProgress").</summary>
public sealed record AnalysisProgressChanged(Guid AnalysisId, Guid DocumentId, Guid OwnerId, string Status, int Percent, string? Step);
