namespace AnaliseDocumentos.Application.Documents;

/// <summary>Pede ao worker para processar (ou retomar) um documento. Processar de novo é seguro: páginas prontas são puladas.</summary>
public sealed record ProcessDocument(Guid DocumentId, Guid OwnerId);

/// <summary>Pede ao worker para apagar o arquivo de um documento já removido do banco.</summary>
public sealed record DeleteStoredFile(string StorageKey);

/// <summary>Andamento do processamento. A API repassa em tempo real só para o dono, pelo SignalR.</summary>
public sealed record DocumentProgressChanged(
    Guid DocumentId,
    Guid OwnerId,
    string Status,
    string Stage,
    int PagesProcessed,
    int? PageCount,
    int ProgressPercent,
    string? FailureReason);
