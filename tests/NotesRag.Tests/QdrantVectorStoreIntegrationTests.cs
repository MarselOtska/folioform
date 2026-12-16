using Microsoft.Extensions.Options;
using NotesRag.Core.Options;
using NotesRag.Infrastructure.Persistence;
using Qdrant.Client;
using Xunit;

namespace NotesRag.Tests;

/// <summary>
/// Runs only when NOTESRAG_QDRANT_HOST is set (e.g. localhost); otherwise it returns without asserting.
/// Exercises the real Qdrant client: payload layout, session filter, expiry filter, score floor and delete.
/// </summary>
public class QdrantVectorStoreIntegrationTests
{
    [Fact]
    public async Task Search_is_scoped_to_session_and_expiry()
    {
        var host = Environment.GetEnvironmentVariable("NOTESRAG_QDRANT_HOST");
        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        var collection = $"itest_{Guid.NewGuid():N}";
        var client = new QdrantClient(host, 6334);
        var store = new QdrantVectorStore(client, Options.Create(new QdrantOptions { Collection = collection }));
        try
        {
            const long now = 1_900_000_000;
            var alpha = new float[] { 1, 0, 0, 0, 0, 0, 0, 0 };
            var beta = new float[] { 0, 1, 0, 0, 0, 0, 0, 0 };

            await store.EnsureCollectionAsync(8, default);
            await store.AddAsync("session-a", ["alpha text"], [alpha], now + 3600, default);
            await store.AddAsync("session-a", ["expired text"], [alpha], now - 10, default);
            await store.AddAsync("session-b", ["other session text"], [alpha], now + 3600, default);
            await store.AddAsync("session-a", ["beta text"], [beta], now + 3600, default);

            var hits = await store.SearchAsync("session-a", alpha, 7, 0.67f, now, default);

            Assert.Contains(hits, h => h.Text == "alpha text");
            Assert.DoesNotContain(hits, h => h.Text == "expired text");
            Assert.DoesNotContain(hits, h => h.Text == "other session text");
            Assert.DoesNotContain(hits, h => h.Text == "beta text"); // cosine 0 is below the 0.67 floor
            Assert.All(hits, h => Assert.True(h.Score >= 0.67f));

            await store.DeleteExpiredAsync(now, default);
            var after = await store.SearchAsync("session-a", alpha, 7, 0.0f, now - 100, default);
            Assert.DoesNotContain(after, h => h.Text == "expired text");
        }
        finally
        {
            await client.DeleteCollectionAsync(collection);
        }
    }
}
