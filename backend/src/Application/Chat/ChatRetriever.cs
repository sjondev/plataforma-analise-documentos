using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AnaliseDocumentos.Application.Chat;

public sealed record RetrievedChunk(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentTitle,
    int PageStart,
    int PageEnd,
    string? Section,
    string Text,
    ChunkKind Kind);

public sealed record RetrievalResult(IReadOnlyList<RetrievedChunk> Chunks, bool SemanticAvailable);

/// <summary>
/// Busca do chat (RAG): combina busca semântica (Qdrant) com busca por palavras (SQL Server) e reordena pela
/// fusão das duas listas (Reciprocal Rank Fusion). Pergunta que cita página ("gráfico da página 15") traz os trechos
/// daquela página primeiro. Sempre filtrada pelo dono e pelos documentos da conversa.
/// </summary>
public sealed partial class ChatRetriever(IAppDbContext db, IEmbeddingService embeddings, IVectorIndex index, ILogger<ChatRetriever> logger)
{
    public const int MaxChunks = 10;
    private const int RrfK = 60;

    private static readonly HashSet<string> StopWords = new(new[]
    {
        "a", "o", "as", "os", "um", "uma", "uns", "umas", "de", "do", "da", "dos", "das", "em", "no", "na", "nos", "nas",
        "por", "para", "pelo", "pela", "com", "sem", "sobre", "entre", "que", "qual", "quais", "quem", "como", "onde",
        "quando", "porque", "por que", "é", "são", "ser", "foi", "isso", "isto", "esse", "essa", "este", "esta", "documento",
        "documentos", "explique", "explica", "fale", "diga", "me", "eu", "você", "voce", "pdf", "página", "pagina", "páginas",
        "paginas", "texto", "principais", "informações", "informacoes", "mais", "muito", "também", "tambem", "existem", "existe",
        "há", "ha", "dele", "dela", "deste", "desta", "neste", "nesta", "ao", "aos", "à", "às", "e", "ou", "se", "não", "nao",
    }.Select(Fold), StringComparer.Ordinal);

    public async Task<RetrievalResult> RetrieveAsync(Guid ownerId, IReadOnlyCollection<Guid> documentIds, string question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var scores = new Dictionary<Guid, double>();

        void Add(IEnumerable<Guid> ranked, double weight)
        {
            var rank = 0;
            foreach (var id in ranked)
            {
                scores[id] = scores.GetValueOrDefault(id) + (weight / (RrfK + ++rank));
            }
        }

        // 1. Páginas citadas na pergunta.
        var pages = PageNumbers(question);
        if (pages.Count > 0)
        {
            var pinned = await db.DocumentChunks.AsNoTracking()
                .Where(c => c.OwnerId == ownerId && documentIds.Contains(c.DocumentId) && pages.Any(p => c.PageStart <= p && c.PageEnd >= p))
                .OrderBy(c => c.Kind == ChunkKind.Element ? 0 : 1).ThenBy(c => c.PageStart).ThenBy(c => c.Ordinal)
                .Select(c => c.Id)
                .Take(8)
                .ToListAsync(ct);
            Add(pinned, 3.0);
        }

        // 2. Semântica.
        var semanticAvailable = true;
        try
        {
            var vector = (await embeddings.EmbedAsync([question], EmbeddingPurpose.Query, ct))[0];
            var hits = await index.SearchAsync(embeddings.ModelKey, ownerId, documentIds, vector, 24, ct);
            Add(hits.Select(h => h.ChunkId), 1.0);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Busca semântica fora do ar: segue só com a busca por palavras (e avisa).
            semanticAvailable = false;
            LogSemanticUnavailable(logger, e);
        }

        // 3. Palavras-chave.
        Add(await LexicalAsync(ownerId, documentIds, question, ct), 1.0);

        var top = scores.OrderByDescending(kv => kv.Value).Take(MaxChunks).Select(kv => kv.Key).ToList();
        if (top.Count == 0)
        {
            return new RetrievalResult([], semanticAvailable);
        }

        var rows = await db.DocumentChunks.AsNoTracking()
            .Where(c => top.Contains(c.Id) && c.OwnerId == ownerId)
            .Join(db.Documents, c => c.DocumentId, d => d.Id, (c, d) => new RetrievedChunk(c.Id, c.DocumentId, d.Title, c.PageStart, c.PageEnd, c.Section, c.Text, c.Kind))
            .ToListAsync(ct);
        var ordered = top.Select(id => rows.FirstOrDefault(r => r.ChunkId == id)).OfType<RetrievedChunk>().ToList();
        return new RetrievalResult(ordered, semanticAvailable);
    }

    /// <summary>Busca por palavras: candidatos por LIKE no SQL e pontuação estilo BM25 na memória.</summary>
    private async Task<IReadOnlyList<Guid>> LexicalAsync(Guid ownerId, IReadOnlyCollection<Guid> documentIds, string question, CancellationToken ct)
    {
        var terms = Keywords(question);
        if (terms.Count == 0)
        {
            return [];
        }

        var query = db.DocumentChunks.AsNoTracking().Where(c => c.OwnerId == ownerId && documentIds.Contains(c.DocumentId));
        var predicate = terms.Aggregate(
            (System.Linq.Expressions.Expression<Func<DocumentChunk, bool>>?)null,
            (acc, term) =>
            {
                var pattern = "%" + EscapeLike(term) + "%";
                // Comparação sem acento e sem maiúsculas: "informacao" acha "Informação".
                System.Linq.Expressions.Expression<Func<DocumentChunk, bool>> one = c => EF.Functions.Like(EF.Functions.Collate(c.Text, "Latin1_General_100_CI_AI"), pattern, "\\");
                return acc is null ? one : Or(acc, one);
            });
        var candidates = await query.Where(predicate!).Select(c => new { c.Id, c.Text }).Take(300).ToListAsync(ct);
        if (candidates.Count == 0)
        {
            return [];
        }

        var normalized = candidates.Select(c => (c.Id, Text: Fold(c.Text))).ToList();
        var avgLength = normalized.Average(c => c.Text.Length);
        var df = terms.ToDictionary(t => t, t => normalized.Count(c => c.Text.Contains(t, StringComparison.Ordinal)));
        const double k1 = 1.2, b = 0.75;
        return normalized
            .Select(c =>
            {
                var score = 0.0;
                foreach (var term in terms)
                {
                    var tf = Occurrences(c.Text, term);
                    if (tf == 0)
                    {
                        continue;
                    }

                    var idf = Math.Log(1 + ((candidates.Count - df[term] + 0.5) / (df[term] + 0.5)));
                    score += idf * (tf * (k1 + 1)) / (tf + (k1 * (1 - b + (b * c.Text.Length / avgLength))));
                }

                return (c.Id, score);
            })
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .Take(24)
            .Select(x => x.Id)
            .ToList();
    }

    /// <summary>"página 15", "páginas 10 e 20", "p. 7", "pág. 3".</summary>
    public static IReadOnlyList<int> PageNumbers(string question)
    {
        var result = new List<int>();
        foreach (Match m in PageReference().Matches(question))
        {
            foreach (Match n in Number().Matches(m.Value))
            {
                if (int.TryParse(n.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page is > 0 and < 100000 && !result.Contains(page))
                {
                    result.Add(page);
                }
            }
        }

        return result.Take(6).ToList();
    }

    public static IReadOnlyList<string> Keywords(string question) => Word().Matches(Fold(question))
        .Select(m => m.Value)
        .Where(w => w.Length >= 3 && !StopWords.Contains(w) && !int.TryParse(w, out _))
        .Distinct()
        .Take(8)
        .ToList();

    /// <summary>Minúsculas e sem acentos, para "informação" achar "informacao".</summary>
    public static string Fold(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    internal static int Occurrences(string text, string term)
    {
        var count = 0;
        for (var i = text.IndexOf(term, StringComparison.Ordinal); i >= 0; i = text.IndexOf(term, i + term.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    internal static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    private static System.Linq.Expressions.Expression<Func<DocumentChunk, bool>> Or(
        System.Linq.Expressions.Expression<Func<DocumentChunk, bool>> left,
        System.Linq.Expressions.Expression<Func<DocumentChunk, bool>> right)
    {
        var parameter = left.Parameters[0];
        var body = System.Linq.Expressions.Expression.OrElse(left.Body, new ParameterReplacer(right.Parameters[0], parameter).Visit(right.Body)!);
        return System.Linq.Expressions.Expression.Lambda<Func<DocumentChunk, bool>>(body, parameter);
    }

    [GeneratedRegex(@"\b(p[áa]ginas?|p[áa]g\.?|p\.)\s*\d+(\s*(,|e|a|até|-|–)\s*\d+)*", RegexOptions.IgnoreCase)]
    private static partial Regex PageReference();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Busca semântica indisponível; usando só a busca por palavras")]
    private static partial void LogSemanticUnavailable(ILogger logger, Exception exception);

    private sealed class ParameterReplacer(System.Linq.Expressions.ParameterExpression from, System.Linq.Expressions.ParameterExpression to)
        : System.Linq.Expressions.ExpressionVisitor
    {
        protected override System.Linq.Expressions.Expression VisitParameter(System.Linq.Expressions.ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
