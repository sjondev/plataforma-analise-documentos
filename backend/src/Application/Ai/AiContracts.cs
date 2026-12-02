namespace AnaliseDocumentos.Application.Ai;

/// <summary>Parte do conteúdo enviado ao modelo: texto ou imagem (PNG).</summary>
public abstract record AiPart;

public sealed record AiText(string Text) : AiPart;

public sealed record AiImage(byte[] Png) : AiPart;

/// <summary>Turno anterior de uma conversa.</summary>
public sealed record AiTurn(bool FromUser, string Text);

/// <summary>
/// Pedido ao modelo. <see cref="System"/> traz as regras (nossas); <see cref="Content"/> traz o pedido e os dados.
/// Conteúdo de documentos vai sempre dentro de <see cref="Content"/>, marcado como dado (ver PromptSafety).
/// </summary>
public sealed record AiRequest(
    Guid UserId,
    string Operation,
    string System,
    IReadOnlyList<AiPart> Content,
    int MaxOutputTokens,
    Guid? DocumentId = null,
    IReadOnlyList<AiTurn>? History = null);

public sealed record AiUsageInfo(long InputTokens, long OutputTokens, decimal CostUsd);

public sealed record AiTextResult(string Text, string Provider, string Model, AiUsageInfo Usage, bool Truncated);

public sealed record AiStructuredResult<T>(T Value, string Provider, string Model, AiUsageInfo Usage);

/// <summary>Preenchido ao fim de um streaming.</summary>
public sealed class AiStreamOutcome
{
    public string Provider { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public AiUsageInfo? Usage { get; set; }

    public bool Truncated { get; set; }

    public bool Refused { get; set; }
}

/// <summary>Situação da IA mostrada na interface (para nunca exibir botão que não funciona sem avisar).</summary>
public sealed record AiStatus(bool Configured, string Provider, string? Model, string? Reason);

/// <summary>
/// Porta de entrada única para modelos de IA: aplica a cota do usuário antes da chamada e registra tokens e custo depois.
/// Implementada na infraestrutura com conectores (Claude, OpenAI) sobre Microsoft.Extensions.AI.
/// </summary>
public interface IAiGateway
{
    AiStatus Status { get; }

    Task<AiTextResult> CompleteAsync(AiRequest request, CancellationToken ct);

    /// <summary>Resposta em JSON validada contra o tipo <typeparamref name="T"/>. Uma nova tentativa se o JSON vier inválido.</summary>
    Task<AiStructuredResult<T>> CompleteStructuredAsync<T>(AiRequest request, CancellationToken ct)
        where T : class;

    IAsyncEnumerable<string> StreamAsync(AiRequest request, AiStreamOutcome outcome, CancellationToken ct);
}

/// <summary>Finalidade do texto: alguns modelos de embedding usam prefixos diferentes para pergunta e documento.</summary>
public enum EmbeddingPurpose
{
    Document,
    Query,
}

/// <summary>Gera vetores de texto para a busca semântica.</summary>
public interface IEmbeddingService
{
    /// <summary>Identifica modelo e dimensão; vetores de modelos diferentes nunca se misturam no índice.</summary>
    string ModelKey { get; }

    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, EmbeddingPurpose purpose, CancellationToken ct);
}

public sealed record VectorPoint(Guid ChunkId, Guid OwnerId, Guid DocumentId, int PageStart, int PageEnd, float[] Vector);

public sealed record VectorHit(Guid ChunkId, Guid DocumentId, float Score);

/// <summary>Banco vetorial. Toda busca exige o dono: não existe consulta sem filtro por usuário.</summary>
public interface IVectorIndex
{
    Task UpsertAsync(string modelKey, IReadOnlyList<VectorPoint> points, CancellationToken ct);

    Task DeleteDocumentAsync(Guid ownerId, Guid documentId, CancellationToken ct);

    Task<IReadOnlyList<VectorHit>> SearchAsync(string modelKey, Guid ownerId, IReadOnlyCollection<Guid> documentIds, float[] query, int limit, CancellationToken ct);
}

/// <summary>Cache de resultados de IA (Redis). Chave inclui hash do arquivo e versão do prompt.</summary>
public interface IAiResultCache
{
    Task<string?> GetAsync(string key, CancellationToken ct);

    Task SetAsync(string key, string value, CancellationToken ct);
}
