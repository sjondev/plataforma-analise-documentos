using System.Text.RegularExpressions;
using AnaliseDocumentos.Application.Ai;
using Grpc.Core;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using static Qdrant.Client.Grpc.Conditions;

namespace AnaliseDocumentos.Infrastructure.Ai;

/// <summary>
/// Índice vetorial no Qdrant. Uma coleção por modelo de embedding (vetores de modelos diferentes não se comparam).
/// Toda busca filtra por dono e por documento; o filtro é montado aqui, não por quem chama.
/// </summary>
internal sealed partial class QdrantVectorIndex(QdrantClient client) : IVectorIndex, IDisposable
{
    private const string Prefix = "chunks_";
    private readonly SemaphoreSlim _createGate = new(1, 1);
    private readonly HashSet<string> _known = [];

    public void Dispose() => _createGate.Dispose();

    public async Task UpsertAsync(string modelKey, IReadOnlyList<VectorPoint> points, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
        {
            return;
        }

        var collection = await EnsureCollectionAsync(modelKey, (ulong)points[0].Vector.Length, ct);
        var structs = points.Select(p => new PointStruct
        {
            Id = p.ChunkId,
            Vectors = p.Vector,
            Payload =
            {
                ["owner_id"] = p.OwnerId.ToString("N"),
                ["document_id"] = p.DocumentId.ToString("N"),
                ["page_start"] = p.PageStart,
                ["page_end"] = p.PageEnd,
            },
        }).ToList();
        await client.UpsertAsync(collection, structs, wait: true, cancellationToken: ct);
    }

    public async Task DeleteDocumentAsync(Guid ownerId, Guid documentId, CancellationToken ct)
    {
        foreach (var collection in (await client.ListCollectionsAsync(ct)).Where(c => c.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            await client.DeleteAsync(
                collection,
                MatchKeyword("owner_id", ownerId.ToString("N")) & MatchKeyword("document_id", documentId.ToString("N")),
                wait: true,
                cancellationToken: ct);
        }
    }

    public async Task<IReadOnlyList<VectorHit>> SearchAsync(string modelKey, Guid ownerId, IReadOnlyCollection<Guid> documentIds, float[] query, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        if (ownerId == Guid.Empty || documentIds.Count == 0)
        {
            return [];
        }

        var collection = CollectionName(modelKey);
        if (!await client.CollectionExistsAsync(collection, ct))
        {
            return [];
        }

        var filter = MatchKeyword("owner_id", ownerId.ToString("N"))
            & Match("document_id", documentIds.Select(d => d.ToString("N")).ToList());
        var hits = await client.QueryAsync(collection, query: query, filter: filter, limit: (ulong)limit, payloadSelector: true, cancellationToken: ct);
        return hits.Select(h => new VectorHit(
                Guid.Parse(h.Id.Uuid),
                Guid.ParseExact(h.Payload["document_id"].StringValue, "N"),
                h.Score))
            .ToList();
    }

    private async Task<string> EnsureCollectionAsync(string modelKey, ulong dimensions, CancellationToken ct)
    {
        var name = CollectionName(modelKey);
        if (_known.Contains(name))
        {
            return name;
        }

        await _createGate.WaitAsync(ct);
        try
        {
            if (!await client.CollectionExistsAsync(name, ct))
            {
                try
                {
                    await client.CreateCollectionAsync(name, new VectorParams { Size = dimensions, Distance = Distance.Cosine }, cancellationToken: ct);
                    await client.CreatePayloadIndexAsync(name, "owner_id", PayloadSchemaType.Keyword, cancellationToken: ct);
                    await client.CreatePayloadIndexAsync(name, "document_id", PayloadSchemaType.Keyword, cancellationToken: ct);
                }
                catch (RpcException e) when (e.StatusCode == StatusCode.AlreadyExists)
                {
                    // Outro processo criou ao mesmo tempo.
                }
            }

            _known.Add(name);
            return name;
        }
        finally
        {
            _createGate.Release();
        }
    }

    internal static string CollectionName(string modelKey) => Prefix + NonAlnum().Replace(modelKey.ToLowerInvariant(), "_");

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlnum();
}
