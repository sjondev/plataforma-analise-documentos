using AnaliseDocumentos.Application.Ai;
using AnaliseDocumentos.Application.Common.Persistence;
using AnaliseDocumentos.Domain.Analysis;
using Microsoft.EntityFrameworkCore;

namespace AnaliseDocumentos.Application.Analysis;

/// <summary>
/// Monta o índice de busca do documento: trechos com contexto no SQL Server (busca textual) e os mesmos trechos
/// como vetores no Qdrant (busca semântica). Refazer é seguro: apaga e recria.
/// </summary>
public sealed class DocumentIndexer(IAppDbContext db, IEmbeddingService embeddings, IVectorIndex index)
{
    private const int UpsertBatch = 64;

    /// <summary>Indexa o texto de todas as páginas e os elementos visuais já interpretados.</summary>
    public async Task<int> IndexAllAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        await db.DocumentChunks.Where(c => c.DocumentId == documentId).ExecuteDeleteAsync(ct);
        await index.DeleteDocumentAsync(ownerId, documentId, ct);

        var pages = await db.DocumentPages.AsNoTracking()
            .Where(p => p.DocumentId == documentId)
            .OrderBy(p => p.Number)
            .Select(p => new ChunkSourcePage(p.Number, p.Text, p.BlocksJson))
            .ToListAsync(ct);

        var chunks = DocumentChunker.Chunk(pages)
            .Select((d, i) => new DocumentChunk(documentId, ownerId, i, d.PageStart, d.PageEnd, d.Section, d.Text, ChunkKind.Text))
            .ToList();
        chunks.AddRange(await ElementChunksAsync(documentId, ownerId, chunks.Count, ct));
        await StoreAsync(chunks, ct);
        return chunks.Count;
    }

    /// <summary>Troca só os trechos de elementos visuais (depois da análise visual), sem refazer o texto.</summary>
    public async Task<int> ReindexElementsAsync(Guid documentId, Guid ownerId, CancellationToken ct)
    {
        await db.DocumentChunks.Where(c => c.DocumentId == documentId && c.Kind == ChunkKind.Element).ExecuteDeleteAsync(ct);
        var next = await db.DocumentChunks.Where(c => c.DocumentId == documentId).MaxAsync(c => (int?)c.Ordinal, ct) ?? -1;
        var chunks = await ElementChunksAsync(documentId, ownerId, next + 1, ct);
        await StoreAsync(chunks, ct);
        return await db.DocumentChunks.CountAsync(c => c.DocumentId == documentId, ct);
    }

    private async Task<List<DocumentChunk>> ElementChunksAsync(Guid documentId, Guid ownerId, int firstOrdinal, CancellationToken ct)
    {
        var elements = await db.PageElements.AsNoTracking()
            .Where(e => e.DocumentId == documentId)
            .OrderBy(e => e.PageNumber).ThenBy(e => e.Ordinal)
            .ToListAsync(ct);
        return elements
            .Select((e, i) => new DocumentChunk(documentId, ownerId, firstOrdinal + i, e.PageNumber, e.PageNumber, null, ElementText.For(e), ChunkKind.Element, e.Id))
            .ToList();
    }

    private async Task StoreAsync(List<DocumentChunk> chunks, CancellationToken ct)
    {
        if (chunks.Count == 0)
        {
            return;
        }

        db.DocumentChunks.AddRange(chunks);
        await db.SaveChangesAsync(ct);

        foreach (var batch in chunks.Chunk(UpsertBatch))
        {
            var vectors = await embeddings.EmbedAsync(batch.Select(c => DocumentChunker.EmbeddingText(c.Section, c.Text)).ToList(), EmbeddingPurpose.Document, ct);
            var points = batch.Select((c, i) => new VectorPoint(c.Id, c.OwnerId, c.DocumentId, c.PageStart, c.PageEnd, vectors[i])).ToList();
            await index.UpsertAsync(embeddings.ModelKey, points, ct);
        }
    }
}

/// <summary>Texto de um elemento visual usado na busca e no chat.</summary>
public static class ElementText
{
    public static string Label(ElementKind kind) => kind switch
    {
        ElementKind.Chart => "Gráfico",
        ElementKind.Table => "Tabela",
        ElementKind.Diagram => "Diagrama",
        ElementKind.Flowchart => "Fluxograma",
        ElementKind.Image => "Imagem",
        ElementKind.Formula => "Fórmula",
        ElementKind.Annotation => "Anotação",
        _ => "Elemento visual",
    };

    public static string For(PageElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var title = string.IsNullOrWhiteSpace(element.Title) ? string.Empty : $": {element.Title}";
        var approx = element.HasApproximateValues ? " (alguns valores são aproximados, lidos visualmente)" : string.Empty;
        return $"[{Label(element.Kind)}{title}, interpretado por IA{approx}]\n{element.Explanation}\n{VisualData.Summary(element.DataJson)}".Trim();
    }
}
