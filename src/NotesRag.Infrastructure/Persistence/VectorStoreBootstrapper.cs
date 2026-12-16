using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NotesRag.Core.Abstractions;

namespace NotesRag.Infrastructure.Persistence;

/// <summary>
/// On startup, learn the embedding dimension and create the Qdrant collection + payload indexes.
/// Retries because Qdrant and the embeddings server may still be starting (compose ordering is not readiness).
/// </summary>
public sealed class VectorStoreBootstrapper(
    IVectorStore vectors,
    IEmbeddingProvider embeddings,
    ILogger<VectorStoreBootstrapper> logger) : IHostedService
{
    private const int MaxAttempts = 20;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var probe = await embeddings.EmbedQueryAsync("dimension test", cancellationToken);
                await vectors.EnsureCollectionAsync(probe.Length, cancellationToken);
                logger.LogInformation("Vector collection ready (dimension {Dimension}).", probe.Length);
                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts && ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Vector store not ready (attempt {Attempt}/{Max}); retrying.", attempt, MaxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
