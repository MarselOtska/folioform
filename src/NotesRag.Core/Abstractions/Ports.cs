namespace NotesRag.Core.Abstractions;

public enum QueryCategory
{
    Definition,
    List,
    Explain,
    Difference,
    Code,
    Other,
}

public sealed record ChatTurn(string UserQuestion, string AssistantAnswer);

public sealed record ProcessingJob(
    string JobId,
    string SessionId,
    string Question,
    bool EnableAdvanceTextDetection,
    string FileName,
    string StorageKey);

public enum SessionState
{
    Unknown,
    Pending,
    Success,
    Failed,
}

public sealed record SessionStatus(SessionState State, int Uploaded, int Processed, int Failed, string? Error);

public sealed record ScoredChunk(string Text, float Score);

public interface IFileStorage
{
    Task UploadAsync(string key, byte[] content, string contentType, CancellationToken ct);

    Task<byte[]> DownloadAsync(string key, CancellationToken ct);
}

/// <summary>Turns an uploaded document into plain text. Dispatch is by file extension.</summary>
public interface IDocumentTextExtractor
{
    string ExtractText(byte[] content, string fileName);
}

public interface IEmbeddingProvider
{
    Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(IReadOnlyList<string> texts, CancellationToken ct);

    Task<float[]> EmbedQueryAsync(string text, CancellationToken ct);
}

public interface IVectorStore
{
    Task EnsureCollectionAsync(int dimension, CancellationToken ct);

    Task AddAsync(string sessionId, IReadOnlyList<string> chunks, IReadOnlyList<float[]> vectors, long expiresAtUnix, CancellationToken ct);

    Task<IReadOnlyList<ScoredChunk>> SearchAsync(string sessionId, float[] queryVector, int limit, float minimumScore, long nowUnix, CancellationToken ct);

    Task DeleteExpiredAsync(long nowUnix, CancellationToken ct);
}

public interface IReranker
{
    /// <summary>Returns the documents the reranker kept, best first, with relevance &lt;= 0 removed.</summary>
    Task<IReadOnlyList<string>> RerankAsync(string query, IReadOnlyList<string> documents, int topN, CancellationToken ct);
}

public interface ILlmClient
{
    /// <summary>Plain completion with a system and a user message.</summary>
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct);

    /// <summary>Completion constrained to a JSON object; returns the raw JSON text.</summary>
    Task<string> CompleteJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct);
}

public interface ISessionStore
{
    Task InitializeTrackingAsync(string sessionId, int uploadedCount, CancellationToken ct);

    Task<long> MarkProcessedAsync(string sessionId, CancellationToken ct);

    Task MarkFailedAsync(string sessionId, string error, CancellationToken ct);

    Task<SessionStatus> GetStatusAsync(string sessionId, CancellationToken ct);

    Task<IReadOnlyList<ChatTurn>> GetHistoryAsync(string sessionId, CancellationToken ct);

    Task AppendTurnAsync(string sessionId, ChatTurn turn, CancellationToken ct);
}

public interface IJobQueue
{
    Task EnqueueAsync(ProcessingJob job, CancellationToken ct);

    Task<ProcessingJob?> DequeueAsync(CancellationToken ct);
}
