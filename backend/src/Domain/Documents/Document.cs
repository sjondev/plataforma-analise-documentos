using AnaliseDocumentos.Domain.Common;

namespace AnaliseDocumentos.Domain.Documents;

/// <summary>PDF enviado por um usuário. O arquivo fica no armazenamento de objetos; aqui ficam os metadados.</summary>
public sealed class Document : Entity, IOwnedResource
{
    public const int MaxTitleLength = 200;

    private readonly List<DocumentTag> _tags = [];
    private readonly List<DocumentPage> _pages = [];

    private Document()
    {
    }

    public Document(Guid ownerId, string originalFileName, long sizeBytes, string sha256, DateTimeOffset now)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("O dono do documento é obrigatório.", nameof(ownerId));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);

        OwnerId = ownerId;
        OriginalFileName = Truncate(string.IsNullOrWhiteSpace(originalFileName) ? "documento.pdf" : originalFileName.Trim(), 255);
        Title = Truncate(TitleFromFileName(OriginalFileName), MaxTitleLength);
        SizeBytes = sizeBytes;
        Sha256 = sha256.ToUpperInvariant();
        StorageKey = $"users/{ownerId:N}/documents/{Id:N}.pdf";
        Status = DocumentStatus.Uploaded;
        Stage = ProcessingStage.Waiting;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid OwnerId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string OriginalFileName { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    /// <summary>SHA-256 do arquivo em hexadecimal. Detecta duplicados do mesmo usuário.</summary>
    public string Sha256 { get; private set; } = string.Empty;

    public string StorageKey { get; private set; } = string.Empty;

    public DocumentStatus Status { get; private set; }

    public ProcessingStage Stage { get; private set; }

    public int? PageCount { get; private set; }

    public int PagesProcessed { get; private set; }

    public int ProcessingAttempts { get; private set; }

    public string? FailureReason { get; private set; }

    public Guid? FolderId { get; private set; }

    public Guid? CategoryId { get; private set; }

    public bool IsFavorite { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? LastOpenedAt { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    /// <summary>Índice de busca (trechos com contexto + vetores). Alimenta o chat e a busca semântica.</summary>
    public IndexStatus IndexStatus { get; private set; }

    public string? IndexFailureReason { get; private set; }

    public int ChunkCount { get; private set; }

    /// <summary>Análise de gráficos, tabelas e diagramas por IA.</summary>
    public VisualAnalysisStatus VisualStatus { get; private set; }

    public string? VisualStatusReason { get; private set; }

    public IReadOnlyCollection<DocumentTag> Tags => _tags;

    public IReadOnlyCollection<DocumentPage> Pages => _pages;

    /// <summary>Percentual de páginas processadas (0 a 100).</summary>
    public int ProgressPercent => Status == DocumentStatus.Ready ? 100
        : PageCount is > 0 ? (int)Math.Floor(PagesProcessed * 100.0 / PageCount.Value) : 0;

    public void Rename(string title, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = Truncate(title.Trim(), MaxTitleLength);
        UpdatedAt = now;
    }

    public void SetCategory(Guid? categoryId, DateTimeOffset now)
    {
        CategoryId = categoryId;
        UpdatedAt = now;
    }

    public void MoveTo(Guid? folderId, DateTimeOffset now)
    {
        FolderId = folderId;
        UpdatedAt = now;
    }

    public void SetFavorite(bool favorite, DateTimeOffset now)
    {
        IsFavorite = favorite;
        UpdatedAt = now;
    }

    public void MarkOpened(DateTimeOffset now) => LastOpenedAt = now;

    public void SetTags(IEnumerable<Tag> tags, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var wanted = tags.DistinctBy(t => t.Id).ToList();
        _tags.RemoveAll(dt => wanted.All(t => t.Id != dt.TagId));
        foreach (var tag in wanted.Where(t => _tags.All(dt => dt.TagId != t.Id)))
        {
            if (tag.OwnerId != OwnerId)
            {
                throw new InvalidOperationException("Tag de outro usuário.");
            }

            _tags.Add(new DocumentTag(Id, tag.Id));
        }

        UpdatedAt = now;
    }

    public void Enqueue(DateTimeOffset now)
    {
        Status = DocumentStatus.Queued;
        Stage = ProcessingStage.Waiting;
        FailureReason = null;
        UpdatedAt = now;
    }

    /// <summary>Início (ou retomada) do processamento. Páginas já feitas são mantidas.</summary>
    public void StartProcessing(DateTimeOffset now)
    {
        if (Status == DocumentStatus.Ready)
        {
            throw new InvalidOperationException("Documento já processado.");
        }

        Status = DocumentStatus.Processing;
        Stage = ProcessingStage.Opening;
        ProcessingAttempts++;
        FailureReason = null;
        UpdatedAt = now;
    }

    /// <summary>Registra o número de páginas e cria as que ainda não existem (retomada não recria as feitas).</summary>
    public void SetPageCount(int pageCount, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCount);
        PageCount = pageCount;
        for (var number = 1; number <= pageCount; number++)
        {
            if (_pages.All(p => p.Number != number))
            {
                _pages.Add(new DocumentPage(Id, number));
            }
        }

        Stage = ProcessingStage.ExtractingText;
        PagesProcessed = _pages.Count(p => p.Status != PageStatus.Pending);
        UpdatedAt = now;
    }

    public void PageCompleted(DateTimeOffset now)
    {
        PagesProcessed = _pages.Count(p => p.Status != PageStatus.Pending);
        UpdatedAt = now;
    }

    public void Complete(DateTimeOffset now)
    {
        if (_pages.Any(p => p.Status == PageStatus.Pending))
        {
            throw new InvalidOperationException("Ainda há páginas pendentes.");
        }

        Status = DocumentStatus.Ready;
        Stage = ProcessingStage.Done;
        PagesProcessed = _pages.Count;
        ProcessedAt = now;
        UpdatedAt = now;
    }

    public void BeginOcr(DateTimeOffset now)
    {
        Stage = ProcessingStage.RecognizingText;
        UpdatedAt = now;
    }

    public void StartIndexing(DateTimeOffset now)
    {
        IndexStatus = IndexStatus.Indexing;
        IndexFailureReason = null;
        UpdatedAt = now;
    }

    public void Indexed(int chunkCount, DateTimeOffset now)
    {
        IndexStatus = IndexStatus.Indexed;
        ChunkCount = chunkCount;
        IndexFailureReason = null;
        UpdatedAt = now;
    }

    public void IndexFailed(string reason, DateTimeOffset now)
    {
        IndexStatus = IndexStatus.Failed;
        IndexFailureReason = Truncate(reason, 500);
        UpdatedAt = now;
    }

    public void StartVisualAnalysis(DateTimeOffset now)
    {
        VisualStatus = VisualAnalysisStatus.Running;
        VisualStatusReason = null;
        UpdatedAt = now;
    }

    /// <summary>Fecha a análise visual a partir da situação de cada página (nenhuma página fica sem explicação).</summary>
    public void FinishVisualAnalysis(DateTimeOffset now)
    {
        var relevant = _pages.Where(p => p.VisualStatus != PageVisualStatus.NotNeeded).ToList();
        if (relevant.Count == 0)
        {
            VisualStatus = VisualAnalysisStatus.NotNeeded;
            VisualStatusReason = null;
        }
        else if (relevant.All(p => p.VisualStatus == PageVisualStatus.Done))
        {
            VisualStatus = VisualAnalysisStatus.Done;
            VisualStatusReason = null;
        }
        else if (relevant.All(p => p.VisualStatus == PageVisualStatus.Unavailable))
        {
            VisualStatus = VisualAnalysisStatus.Unavailable;
            VisualStatusReason = relevant.Count == 1
                ? relevant[0].VisualLimitation
                : Truncate($"Nenhuma das {relevant.Count} páginas com gráficos, tabelas ou imagens foi interpretada. Motivo: {relevant[0].VisualLimitation}");
        }
        else
        {
            VisualStatus = VisualAnalysisStatus.Partial;
            var missing = relevant.Count(p => p.VisualStatus != PageVisualStatus.Done);
            VisualStatusReason = $"{missing} de {relevant.Count} páginas com gráficos, tabelas ou imagens não puderam ser analisadas. Veja o motivo de cada uma no relatório de cobertura.";
        }

        UpdatedAt = now;
    }

    public void BeginFinishing(DateTimeOffset now)
    {
        Stage = ProcessingStage.Finishing;
        UpdatedAt = now;
    }

    public void Fail(string reason, DateTimeOffset now)
    {
        Status = DocumentStatus.Failed;
        FailureReason = Truncate(reason, 500);
        UpdatedAt = now;
    }

    private static string TitleFromFileName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ').Trim();
        return string.IsNullOrWhiteSpace(name) ? "Documento sem nome" : name;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static string Truncate(string text) =>
        text.Length <= DocumentPage.MaxLimitationLength ? text : text[..(DocumentPage.MaxLimitationLength - 1)] + "…";
}
