using Microsoft.Extensions.Logging;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Rag;

namespace NotesRag.Core.Ingestion;

/// <summary>
/// One queue job = download a PDF, extract text, index it, bump the session counter.
/// Replaces the BullMQ worker plus the AI service's /api/upload handler.
/// Client-visible failure text is a short stage reason; full exceptions go to the log only.
/// </summary>
public sealed class IngestionPipeline(
    IFileStorage storage,
    IDocumentTextExtractor extractor,
    RagService rag,
    ISessionStore sessions,
    ILogger<IngestionPipeline> logger)
{
    public async Task ProcessAsync(ProcessingJob job, CancellationToken ct)
    {
        byte[] pdf;
        try
        {
            pdf = await storage.DownloadAsync(job.StorageKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await FailAsync(job, "could not be read from storage", ex, ct);
            throw;
        }

        string text;
        try
        {
            text = extractor.ExtractText(pdf, job.FileName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await FailAsync(job, "could not be read as a document", ex, ct);
            throw;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            await FailAsync(job, "has no extractable text", null, ct);
            throw new InvalidOperationException($"No extractable text in '{job.FileName}'.");
        }

        try
        {
            await rag.IngestAsync(job.SessionId, text, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await FailAsync(job, "could not be indexed", ex, ct);
            throw;
        }

        await sessions.MarkProcessedAsync(job.SessionId, ct);
    }

    private async Task FailAsync(ProcessingJob job, string reason, Exception? cause, CancellationToken ct)
    {
        logger.LogError(cause, "Job {JobId} failed ({Reason}) for session {SessionId}.", job.JobId, reason, job.SessionId);
        await sessions.MarkFailedAsync(job.SessionId, $"'{job.FileName}' {reason}.", ct);
    }
}
