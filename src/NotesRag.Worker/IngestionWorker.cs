using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Ingestion;

namespace NotesRag.Worker;

/// <summary>
/// Pops ingestion jobs from Redis and runs the pipeline. Replaces worker.js (BullMQ, concurrency from CONCURRENCY).
/// Also prunes expired vectors hourly; the Python service defined cleanup_expired() but never called it.
/// </summary>
public sealed class IngestionWorker(
    IJobQueue queue,
    IngestionPipeline pipeline,
    IVectorStore vectors,
    TimeProvider clock,
    IConfiguration configuration,
    ILogger<IngestionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var concurrency = Math.Max(1, configuration.GetValue("Worker:Concurrency", 1));
        logger.LogInformation("Ingestion worker started with concurrency {Concurrency}.", concurrency);

        var consumers = Enumerable.Range(0, concurrency).Select(_ => ConsumeAsync(stoppingToken));
        var cleanup = CleanupAsync(stoppingToken);

        await Task.WhenAll(consumers.Append(cleanup));
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            ProcessingJob? job;
            try
            {
                job = await queue.DequeueAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Dequeue failed; backing off.");
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                continue;
            }

            if (job is null)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
                continue;
            }

            try
            {
                await pipeline.ProcessAsync(job, ct);
                logger.LogInformation("Job {JobId} processed for session {SessionId}.", job.JobId, job.SessionId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The pipeline already recorded the failure against the session.
                logger.LogError(ex, "Job {JobId} failed for session {SessionId}.", job.JobId, job.SessionId);
            }
        }
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    await vectors.DeleteExpiredAsync(clock.GetUtcNow().ToUnixTimeSeconds(), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Expired-vector cleanup failed; will retry next tick.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }
}
