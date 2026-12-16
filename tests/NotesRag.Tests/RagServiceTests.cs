using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;
using NotesRag.Core.Rag;
using Xunit;

namespace NotesRag.Tests;

public class RagServiceTests
{
    [Fact]
    public async Task Answer_uses_reranked_context_history_and_records_the_turn()
    {
        var llm = new FakeLlm { Answer = "Recursion is a function calling itself." };
        var vectors = new FakeVectors
        {
            Hits = [new ScoredChunk("chunk A", 0.9f), new ScoredChunk("chunk B", 0.8f), new ScoredChunk("chunk C", 0.7f)],
        };
        var reranker = new FakeReranker { Keep = ["chunk B", "chunk A"] };
        var sessions = new FakeSessions();
        sessions.History.Add(new ChatTurn("What is a stack?", "A LIFO structure."));

        var service = Build(llm, vectors, reranker, sessions, new FakeEmbeddings());

        var answer = await service.AnswerAsync("session-1", "Explain recursion", CancellationToken.None);

        Assert.Equal("Recursion is a function calling itself.", answer);
        Assert.Equal(["chunk A", "chunk B", "chunk C"], reranker.LastDocuments);
        Assert.Equal(3, reranker.LastTopN); // classifier returned non-JSON -> QueryCategory.Other -> k=3
        Assert.Contains("chunk B\n\nchunk A", llm.LastUserPrompt);
        Assert.Contains("What is a stack?", llm.LastUserPrompt);
        Assert.Contains("Explain recursion", llm.LastUserPrompt);
        Assert.Equal(("Explain recursion", answer), (sessions.Appended[0].UserQuestion, sessions.Appended[0].AssistantAnswer));
    }

    [Fact]
    public async Task No_candidates_skips_reranker_and_still_answers()
    {
        var llm = new FakeLlm { Answer = "I couldn't find sufficient information in the retrieved document chunks to answer this question." };
        var reranker = new FakeReranker();
        var service = Build(llm, new FakeVectors(), reranker, new FakeSessions(), new FakeEmbeddings());

        await service.AnswerAsync("session-1", "Anything?", CancellationToken.None);

        Assert.Null(reranker.LastDocuments);
    }

    [Fact]
    public async Task Search_uses_the_original_candidate_count_and_score_floor()
    {
        var vectors = new FakeVectors();
        var service = Build(new FakeLlm(), vectors, new FakeReranker(), new FakeSessions(), new FakeEmbeddings());

        await service.AnswerAsync("session-1", "q", CancellationToken.None);

        Assert.Equal(7, vectors.LastLimit);
        Assert.Equal(0.67f, vectors.LastMinimumScore);
    }

    [Fact]
    public async Task Ingest_sets_expiry_from_the_clock_plus_ttl()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_000_000));
        var vectors = new FakeVectors();
        var service = new RagService(new FakeEmbeddings(), vectors, new FakeReranker(), new FakeLlm(), new FakeSessions(),
            Options.Create(new RagOptions()), clock);

        await service.IngestAsync("session-1", "Some notes about graphs.", CancellationToken.None);

        Assert.Equal(1_000_000 + 86_400, vectors.LastExpiresAt);
        Assert.Single(vectors.LastChunks!);
    }

    [Fact]
    public void Rag_prompt_replaces_all_placeholders()
    {
        var prompt = RagPrompts.BuildUserPrompt("HIST", "CTX", "Q?");

        Assert.DoesNotContain("{previous_conversation}", prompt);
        Assert.DoesNotContain("{document_context}", prompt);
        Assert.DoesNotContain("{question}", prompt);
        Assert.Contains("HIST", prompt);
        Assert.Contains("CTX", prompt);
        Assert.Contains("Q?", prompt);
    }

    private static RagService Build(FakeLlm llm, FakeVectors vectors, FakeReranker reranker, FakeSessions sessions, FakeEmbeddings embeddings) =>
        new(embeddings, vectors, reranker, llm, sessions, Options.Create(new RagOptions()), new FakeTimeProvider());

    private sealed class FakeEmbeddings : IEmbeddingProvider
    {
        public Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => new[] { 1f, 0f }).ToList());

        public Task<float[]> EmbedQueryAsync(string text, CancellationToken ct) => Task.FromResult(new[] { 1f, 0f });
    }

    private sealed class FakeVectors : IVectorStore
    {
        public IReadOnlyList<ScoredChunk> Hits { get; set; } = [];
        public int LastLimit { get; private set; }
        public float LastMinimumScore { get; private set; }
        public long LastExpiresAt { get; private set; }
        public IReadOnlyList<string>? LastChunks { get; private set; }

        public Task EnsureCollectionAsync(int dimension, CancellationToken ct) => Task.CompletedTask;

        public Task AddAsync(string sessionId, IReadOnlyList<string> chunks, IReadOnlyList<float[]> vectors, long expiresAtUnix, CancellationToken ct)
        {
            LastChunks = chunks;
            LastExpiresAt = expiresAtUnix;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ScoredChunk>> SearchAsync(string sessionId, float[] queryVector, int limit, float minimumScore, long nowUnix, CancellationToken ct)
        {
            LastLimit = limit;
            LastMinimumScore = minimumScore;
            return Task.FromResult(Hits);
        }

        public Task DeleteExpiredAsync(long nowUnix, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FakeReranker : IReranker
    {
        public IReadOnlyList<string> Keep { get; set; } = [];
        public IReadOnlyList<string>? LastDocuments { get; private set; }
        public int LastTopN { get; private set; }

        public Task<IReadOnlyList<string>> RerankAsync(string query, IReadOnlyList<string> documents, int topN, CancellationToken ct)
        {
            LastDocuments = documents;
            LastTopN = topN;
            return Task.FromResult(Keep);
        }
    }

    private sealed class FakeLlm : ILlmClient
    {
        public string Answer { get; set; } = "answer";
        public string LastUserPrompt { get; private set; } = string.Empty;

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct)
        {
            LastUserPrompt = userPrompt;
            return Task.FromResult(Answer);
        }

        // Not valid JSON on purpose: the planner must fall back to the default k.
        public Task<string> CompleteJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct) =>
            Task.FromResult("not json");
    }

    private sealed class FakeSessions : ISessionStore
    {
        public List<ChatTurn> History { get; } = [];
        public List<ChatTurn> Appended { get; } = [];

        public Task InitializeTrackingAsync(string sessionId, int uploadedCount, CancellationToken ct) => Task.CompletedTask;
        public Task<long> MarkProcessedAsync(string sessionId, CancellationToken ct) => Task.FromResult(1L);
        public Task MarkFailedAsync(string sessionId, string error, CancellationToken ct) => Task.CompletedTask;
        public Task<SessionStatus> GetStatusAsync(string sessionId, CancellationToken ct) =>
            Task.FromResult(new SessionStatus(SessionState.Pending, 1, 0, 0, null));

        public Task<IReadOnlyList<ChatTurn>> GetHistoryAsync(string sessionId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ChatTurn>>(History);

        public Task AppendTurnAsync(string sessionId, ChatTurn turn, CancellationToken ct)
        {
            Appended.Add(turn);
            return Task.CompletedTask;
        }
    }
}
