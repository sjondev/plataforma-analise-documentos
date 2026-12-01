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
    Finishing,
    Done,
}

public enum PageStatus
{
    Pending,
    Done,

    /// <summary>Página sem texto extraível (provavelmente imagem escaneada). OCR chega na fase 3.</summary>
    NoText,
    Failed,
}
