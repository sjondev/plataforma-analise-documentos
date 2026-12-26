using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Chat;
using AnaliseDocumentos.Application.Common.Errors;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Application.Common.Security;
using AnaliseDocumentos.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AnaliseDocumentos.Application.Documents;

/// <summary>
/// Busca no conteúdo dos documentos, por relevância. Junta três listas pela fusão de ranking (Reciprocal Rank Fusion,
/// a mesma do chat): páginas com a frase exata, páginas com as palavras (pontuação BM25, sem acento e sem maiúsculas)
/// e trechos parecidos pelo sentido (embeddings no Qdrant), que acham sinônimos e outras formas de dizer.
/// Sempre filtrada pelo dono. Se a busca por sentido estiver fora do ar, segue só com as palavras e avisa.
/// </summary>
public sealed partial class ContentSearch(
    IAppDbContext db,
    ICurrentUser currentUser,
    IEmbeddingService embeddings,
    IVectorIndex index,
    ILogger<ContentSearch> logger)
{
    public const int MaxHits = 50;

    /// <summary>
    /// Semelhança mínima (cosseno) para um trecho entrar só pelo sentido. Abaixo disso o modelo local devolve
    /// "o menos distante", que pode não ter nada a ver. Medido com o modelo multilíngue padrão (docs/api/rotas.md).
    /// </summary>
    public const float MinMeaningScore = 0.35f;

    private const int RrfK = 60;
    private const int Candidates = 400;

    public async Task<SearchResponse> SearchAsync(string query, Guid? documentId, CancellationToken ct)
    {
        var ownerId = currentUser.RequiredId;
        var term = (query ?? string.Empty).Trim();
        if (term.Length < 2 || term.Length > 100)
        {
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["q"] = ["Digite de 2 a 100 caracteres."] });
        }

        var documents = await db.Documents.AsNoTracking()
            .Where(d => d.OwnerId == ownerId && d.Status == DocumentStatus.Ready && (documentId == null || d.Id == documentId))
            .Select(d => new { d.Id, d.Title, d.UpdatedAt })
            .ToListAsync(ct);
        if (documents.Count == 0)
        {
            return new SearchResponse(term, [], false, true);
        }

        var titles = documents.ToDictionary(d => d.Id, d => d.Title);
        var docIds = documents.Select(d => d.Id).ToList();
        var folded = ChatRetriever.Fold(term);
        var words = ChatRetriever.Keywords(term);
        if (words.Count == 0)
        {
            // Só palavras curtas ou comuns ("de", "IA"): procura a expressão inteira.
            words = [folded];
        }

        // 1. Palavras: páginas candidatas pelo LIKE (sem acento) e pontuação BM25 na memória.
        var pages = await LexicalCandidatesAsync(docIds, words, ct);
        var hits = new Dictionary<(Guid Doc, int Page), Candidate>();
        var exact = new List<(Guid, int)>();
        var ranked = new List<((Guid, int) Key, double Score)>();
        if (pages.Count > 0)
        {
            var texts = pages.Select(p => (p.DocumentId, p.Number, Text: p.Text, Folded: ChatRetriever.Fold(p.Text))).ToList();
            var avgLength = texts.Average(t => (double)t.Folded.Length);
            var df = words.ToDictionary(w => w, w => texts.Count(t => t.Folded.Contains(w, StringComparison.Ordinal)));
            const double k1 = 1.2, b = 0.75;
            foreach (var t in texts)
            {
                var score = 0.0;
                foreach (var w in words)
                {
                    var tf = ChatRetriever.Occurrences(t.Folded, w);
                    if (tf == 0)
                    {
                        continue;
                    }

                    var idf = Math.Log(1 + ((texts.Count - df[w] + 0.5) / (df[w] + 0.5)));
                    score += idf * (tf * (k1 + 1)) / (tf + (k1 * (1 - b + (b * t.Folded.Length / avgLength))));
                }

                if (score <= 0)
                {
                    continue;
                }

                var key = (t.DocumentId, t.Number);
                var isExact = t.Folded.Contains(folded, StringComparison.Ordinal);
                ranked.Add((key, score));
                if (isExact)
                {
                    exact.Add(key);
                }

                hits[key] = new Candidate(t.DocumentId, t.Number, LibraryService.Snippet(t.Text, isExact ? term : BestWord(t.Folded, words) ?? term), isExact ? SearchMatch.Exact : SearchMatch.Words);
            }
        }

        // 2. Sentido: trechos parecidos no índice vetorial (acha "correção pela inflação" para "reajuste pelo IPCA").
        var meaningAvailable = true;
        var meaning = new List<(Guid, int)>();
        try
        {
            var vector = (await embeddings.EmbedAsync([term], EmbeddingPurpose.Query, ct))[0];
            var vectorHits = (await index.SearchAsync(embeddings.ModelKey, ownerId, docIds, vector, 30, ct)).Where(h => h.Score >= MinMeaningScore).ToList();
            if (vectorHits.Count > 0)
            {
                var ids = vectorHits.Select(h => h.ChunkId).ToList();
                var chunks = await db.DocumentChunks.AsNoTracking()
                    .Where(c => c.OwnerId == ownerId && ids.Contains(c.Id))
                    .Select(c => new { c.Id, c.DocumentId, c.PageStart, c.Text })
                    .ToListAsync(ct);
                foreach (var hit in vectorHits)
                {
                    var chunk = chunks.FirstOrDefault(c => c.Id == hit.ChunkId);
                    if (chunk is null || !titles.ContainsKey(chunk.DocumentId))
                    {
                        continue;
                    }

                    var key = (chunk.DocumentId, chunk.PageStart);
                    if (!meaning.Contains(key))
                    {
                        meaning.Add(key);
                    }

                    hits.TryAdd(key, new Candidate(chunk.DocumentId, chunk.PageStart, LibraryService.Snippet(chunk.Text, string.Empty), SearchMatch.Meaning));
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            meaningAvailable = false;
            LogMeaningUnavailable(logger, e);
        }

        // 3. Fusão: frase exata pesa mais; depois palavras e sentido.
        var scores = new Dictionary<(Guid, int), double>();
        void Add(IEnumerable<(Guid, int)> list, double weight)
        {
            var rank = 0;
            foreach (var key in list)
            {
                scores[key] = scores.GetValueOrDefault(key) + (weight / (RrfK + ++rank));
            }
        }

        Add(exact.OrderByDescending(k => ranked.First(r => r.Key == k).Score), 2.0);
        Add(ranked.OrderByDescending(r => r.Score).Select(r => r.Key), 1.0);
        Add(meaning, 1.0);

        var ordered = scores.OrderByDescending(s => s.Value).ThenBy(s => s.Key.Item2).Select(s => hits[s.Key]).ToList();
        var result = ordered.Take(MaxHits).Select(c => new SearchHit(c.DocumentId, titles[c.DocumentId], c.Page, c.Snippet, c.Match)).ToList();
        return new SearchResponse(term, result, ordered.Count > MaxHits || pages.Count >= Candidates, meaningAvailable);
    }

    private async Task<List<PageRow>> LexicalCandidatesAsync(List<Guid> docIds, IReadOnlyList<string> words, CancellationToken ct)
    {
        var query = db.DocumentPages.AsNoTracking().Where(p => p.Text != null && docIds.Contains(p.DocumentId));
        System.Linq.Expressions.Expression<Func<DocumentPage, bool>>? predicate = null;
        foreach (var word in words)
        {
            var like = "%" + ChatRetriever.EscapeLike(word) + "%";
            System.Linq.Expressions.Expression<Func<DocumentPage, bool>> one =
                p => EF.Functions.Like(EF.Functions.Collate(p.Text!, "Latin1_General_100_CI_AI"), like, "\\");
            predicate = predicate is null ? one : OrElse(predicate, one);
        }

        return await query.Where(predicate!).Select(p => new PageRow(p.DocumentId, p.Number, p.Text!)).Take(Candidates).ToListAsync(ct);
    }

    private static string? BestWord(string folded, IReadOnlyList<string> words) =>
        words.Where(w => folded.Contains(w, StringComparison.Ordinal)).OrderByDescending(w => w.Length).FirstOrDefault();

    private static System.Linq.Expressions.Expression<Func<DocumentPage, bool>> OrElse(
        System.Linq.Expressions.Expression<Func<DocumentPage, bool>> left,
        System.Linq.Expressions.Expression<Func<DocumentPage, bool>> right)
    {
        var parameter = left.Parameters[0];
        var body = System.Linq.Expressions.Expression.OrElse(left.Body, new Replace(right.Parameters[0], parameter).Visit(right.Body)!);
        return System.Linq.Expressions.Expression.Lambda<Func<DocumentPage, bool>>(body, parameter);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Busca por sentido indisponível; usando só as palavras")]
    private static partial void LogMeaningUnavailable(ILogger logger, Exception exception);

    private sealed record PageRow(Guid DocumentId, int Number, string Text);

    private sealed record Candidate(Guid DocumentId, int Page, string Snippet, SearchMatch Match);

    private sealed class Replace(System.Linq.Expressions.ParameterExpression from, System.Linq.Expressions.ParameterExpression to)
        : System.Linq.Expressions.ExpressionVisitor
    {
        protected override System.Linq.Expressions.Expression VisitParameter(System.Linq.Expressions.ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
