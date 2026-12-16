namespace NotesRag.Core.Options;

/// <summary>
/// Tuning values that were module-level constants or env vars in the Python service.
/// Bind from the "Rag" configuration section (env: Rag__ChunkSize, Rag__VectorTtlSeconds, ...).
/// </summary>
public sealed class RagOptions
{
    public const string SectionName = "Rag";

    /// <summary>Original CHUNK_SIZE (characters).</summary>
    public int ChunkSize { get; set; } = 1000;

    /// <summary>Original CHUNK_OVERLAP (characters).</summary>
    public int ChunkOverlap { get; set; } = 150;

    /// <summary>Original VECTOR_TTL (seconds a session's vectors stay queryable).</summary>
    public int VectorTtlSeconds { get; set; } = 86_400;

    /// <summary>Original Qdrant search: k=7 candidates before score filtering.</summary>
    public int CandidateCount { get; set; } = 7;

    /// <summary>Original hard-coded score floor (score &gt;= 0.67).</summary>
    public float MinimumSimilarity { get; set; } = 0.67f;

    /// <summary>Original chat history key TTL (session:{id}:chats, 3600 s).</summary>
    public int ChatHistoryTtlSeconds { get; set; } = 3_600;

    /// <summary>Original user:{id} tracking hash TTL (7200 s).</summary>
    public int SessionTrackingTtlSeconds { get; set; } = 7_200;

    /// <summary>Number of history turns sent to the LLM. The Python code sent the whole list.</summary>
    public int MaxHistoryTurns { get; set; } = 20;
}

public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>Groq exposes an OpenAI-compatible endpoint.</summary>
    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Original ChatGroq(model_name="openai/gpt-oss-120b").</summary>
    public string Model { get; set; } = "openai/gpt-oss-120b";
}

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    /// <summary>
    /// Base URL of a Hugging Face text-embeddings-inference server (POST /embed).
    /// Replaces the in-process sentence-transformers model used by the Python service.
    /// </summary>
    public string BaseUrl { get; set; } = "http://embeddings:80";
}

public sealed class RerankerOptions
{
    public const string SectionName = "Reranker";

    public string BaseUrl { get; set; } = "https://api.jina.ai/v1";

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Original Jina model name.</summary>
    public string Model { get; set; } = "jina-reranker-v3.5";
}

public sealed class QdrantOptions
{
    public const string SectionName = "Qdrant";

    public string Url { get; set; } = "http://qdrant:6334";

    public string? ApiKey { get; set; }

    public string Collection { get; set; } = "notes";
}

public sealed class RedisOptions
{
    public const string SectionName = "Redis";

    public string ConnectionString { get; set; } = "redis:6379";

    /// <summary>Redis list used as the ingestion job queue (replaces BullMQ's "pdf-processing").</summary>
    public string JobQueueKey { get; set; } = "queue:pdf-processing";
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Bucket { get; set; } = string.Empty;

    public string Region { get; set; } = "ap-south-1";

    /// <summary>Upper bound per uploaded PDF. The frontend advertises 10 MB; the Node backend enforced 5 MB.</summary>
    public long MaxFileBytes { get; set; } = 10L * 1024 * 1024;
}
