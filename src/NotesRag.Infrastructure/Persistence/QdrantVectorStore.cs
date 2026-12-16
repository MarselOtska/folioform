using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using Conditions = Qdrant.Client.Grpc.Conditions;
using Range = Qdrant.Client.Grpc.Range; // avoid clash with System.Range

namespace NotesRag.Infrastructure.Persistence;

/// <summary>
/// Qdrant collection with cosine distance. Payload is flat: page_content, session_id, expires_at.
/// (The Python service used LangChain's nested metadata.* layout; this rebuild is not data-compatible with it.)
/// </summary>
public sealed class QdrantVectorStore(QdrantClient client, IOptions<QdrantOptions> options) : IVectorStore
{
    private readonly string _collection = options.Value.Collection;

    public async Task EnsureCollectionAsync(int dimension, CancellationToken ct)
    {
        if (!await client.CollectionExistsAsync(_collection, ct))
        {
            await client.CreateCollectionAsync(
                _collection,
                new VectorParams { Size = (ulong)dimension, Distance = Distance.Cosine },
                cancellationToken: ct);
        }

        await client.CreatePayloadIndexAsync(_collection, "session_id", PayloadSchemaType.Keyword, cancellationToken: ct);
        await client.CreatePayloadIndexAsync(_collection, "expires_at", PayloadSchemaType.Integer, cancellationToken: ct);
    }

    public async Task AddAsync(string sessionId, IReadOnlyList<string> chunks, IReadOnlyList<float[]> vectors, long expiresAtUnix, CancellationToken ct)
    {
        if (chunks.Count != vectors.Count)
        {
            throw new ArgumentException("Chunk and vector counts differ.");
        }

        var points = new List<PointStruct>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            points.Add(new PointStruct
            {
                Id = Guid.NewGuid(),
                Vectors = vectors[i],
                Payload =
                {
                    ["page_content"] = chunks[i],
                    ["session_id"] = sessionId,
                    ["expires_at"] = expiresAtUnix,
                },
            });
        }

        if (points.Count > 0)
        {
            await client.UpsertAsync(_collection, points, wait: true, cancellationToken: ct);
        }
    }

    public async Task<IReadOnlyList<ScoredChunk>> SearchAsync(string sessionId, float[] queryVector, int limit, float minimumScore, long nowUnix, CancellationToken ct)
    {
        var filter = Conditions.MatchKeyword("session_id", sessionId) & Conditions.Range("expires_at", new Range { Gt = nowUnix });

        var points = await client.QueryAsync(
            _collection,
            query: queryVector,
            filter: filter,
            scoreThreshold: minimumScore,
            limit: (ulong)limit,
            payloadSelector: new[] { "page_content" },
            cancellationToken: ct);

        return points
            .Where(p => p.Score >= minimumScore)
            .Select(p => new ScoredChunk(p.Payload["page_content"].StringValue, p.Score))
            .ToList();
    }

    public async Task DeleteExpiredAsync(long nowUnix, CancellationToken ct)
    {
        await client.DeleteAsync(
            _collection,
            new Filter { Must = { Conditions.Range("expires_at", new Range { Lt = nowUnix }) } },
            cancellationToken: ct);
    }
}
