using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;

namespace NotesRag.Core.Rag;

/// <summary>
/// Ingest and answer. Replaces RAGEngine (app/rag/engine.py) and VectorStore.search.
/// </summary>
public sealed class RagService(
    IEmbeddingProvider embeddings,
    IVectorStore vectors,
    IReranker reranker,
    ILlmClient llm,
    ISessionStore sessions,
    IOptions<RagOptions> options,
    TimeProvider clock)
{
    private readonly RagOptions _options = options.Value;

    public async Task IngestAsync(string sessionId, string documentText, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(documentText))
        {
            throw new InvalidOperationException("Document contains no extractable text.");
        }

        var chunks = TextChunker.Split(documentText, _options.ChunkSize, _options.ChunkOverlap);
        if (chunks.Count == 0)
        {
            throw new InvalidOperationException("Document produced no chunks.");
        }

        var vectorsForChunks = await embeddings.EmbedDocumentsAsync(chunks, ct);
        var expiresAt = clock.GetUtcNow().ToUnixTimeSeconds() + _options.VectorTtlSeconds;

        await vectors.AddAsync(sessionId, chunks, vectorsForChunks, expiresAt, ct);
    }

    public async Task<string> AnswerAsync(string sessionId, string question, CancellationToken ct)
    {
        var category = await ClassifyAsync(question, ct);
        var topK = QueryPlanner.TopK(category);

        var queryVector = await embeddings.EmbedQueryAsync(question, ct);
        var now = clock.GetUtcNow().ToUnixTimeSeconds();

        var candidates = await vectors.SearchAsync(
            sessionId, queryVector, _options.CandidateCount, _options.MinimumSimilarity, now, ct);

        IReadOnlyList<string> context = candidates.Count == 0
            ? Array.Empty<string>()
            : await reranker.RerankAsync(question, candidates.Select(c => c.Text).ToList(), topK, ct);

        var history = await sessions.GetHistoryAsync(sessionId, ct);
        var historyText = FormatHistory(history.TakeLast(_options.MaxHistoryTurns));

        var userPrompt = RagPrompts.BuildUserPrompt(
            historyText,
            string.Join("\n\n", context),
            question);

        var answer = await llm.CompleteAsync(RagPrompts.AgentSystemPrompt, userPrompt, ct);

        await sessions.AppendTurnAsync(sessionId, new ChatTurn(question, answer), ct);
        return answer;
    }

    private async Task<QueryCategory> ClassifyAsync(string question, CancellationToken ct)
    {
        try
        {
            var json = await llm.CompleteJsonAsync(QueryPlanner.ClassifierSystemPrompt, question, ct);
            return QueryPlanner.ParseCategory(json);
        }
        catch (System.Text.Json.JsonException)
        {
            // A malformed classification should not fail the whole question; fall back to the default k.
            return QueryCategory.Other;
        }
    }

    private static string FormatHistory(IEnumerable<ChatTurn> turns)
    {
        var lines = turns.Select(t => $"User: {t.UserQuestion}\nAssistant: {t.AssistantAnswer}");
        var text = string.Join("\n\n", lines);
        return text.Length == 0 ? "None" : text;
    }
}
