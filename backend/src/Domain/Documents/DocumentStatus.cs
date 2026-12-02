namespace AnaliseDocumentos.Domain.Documents;

/// <summary>Situação do documento na plataforma. Valores gravados como texto: não renomeie sem migration.</summary>
public enum DocumentStatus
{
    /// <summary>Arquivo recebido e guardado; aguardando entrar na fila.</summary>
    Uploaded,

    /// <summary>Na fila de processamento.</summary>
    Queued,

    /// <summary>Sendo processado pelo worker.</summary>
    Processing,

    /// <summary>Processado. Páginas com limitação (ex.: sem texto) ficam marcadas em <see cref="DocumentPage"/>.</summary>
    Ready,

    /// <summary>Falhou depois de todas as tentativas. O motivo fica em <see cref="Document.FailureReason"/>.</summary>
    Failed,
}

/// <summary>Etapa atual do processamento, mostrada ao usuário em tempo real.</summary>
public enum ProcessingStage
{
    Waiting,
    Opening,
    ExtractingText,

    /// <summary>Reconhecendo texto de páginas digitalizadas (OCR).</summary>
    RecognizingText,
    Finishing,
    Done,
}

public enum PageStatus
{
    Pending,
    Done,

    /// <summary>Página sem texto, nem pelo PDF nem pelo OCR (ex.: só uma foto sem escrita). O motivo fica em Limitation.</summary>
    NoText,
    Failed,
}

/// <summary>De onde veio o texto da página.</summary>
public enum TextSource
{
    None,

    /// <summary>Texto selecionável gravado no próprio PDF.</summary>
    TextLayer,

    /// <summary>Reconhecido na imagem da página (Tesseract, português).</summary>
    Ocr,
}

/// <summary>Situação da análise visual (gráficos, tabelas, diagramas) de uma página.</summary>
public enum PageVisualStatus
{
    /// <summary>A página não tem elementos visuais que precisem de análise.</summary>
    NotNeeded,
    Pending,
    Done,
    Failed,

    /// <summary>Não foi feita: IA não configurada ou cota esgotada. O motivo fica em VisualLimitation.</summary>
    Unavailable,
}

/// <summary>Situação do índice de busca (trechos e vetores) do documento.</summary>
public enum IndexStatus
{
    NotStarted,
    Indexing,
    Indexed,
    Failed,
}

/// <summary>Situação da análise visual do documento inteiro.</summary>
public enum VisualAnalysisStatus
{
    NotStarted,
    Running,
    Done,

    /// <summary>Terminou, mas algumas páginas não puderam ser analisadas (motivo por página).</summary>
    Partial,

    /// <summary>Não foi feita (IA não configurada ou cota esgotada).</summary>
    Unavailable,

    /// <summary>Nenhuma página precisava de análise visual.</summary>
    NotNeeded,
}
