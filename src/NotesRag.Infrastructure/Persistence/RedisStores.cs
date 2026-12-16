using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;
using StackExchange.Redis;

namespace NotesRag.Infrastructure.Persistence;

/// <summary>
/// Keeps the Python/Node key layout so existing Redis data stays readable:
///   user:{sessionId}              hash  uploaded_pdf, processed_pdf (+ failed_pdf, last_error)
///   session:{sessionId}:chats    list  JSON {"user_question","assistant_answer"}
/// </summary>
public sealed class RedisSessionStore(IConnectionMultiplexer redis, IOptions<RagOptions> rag) : ISessionStore
{
    private readonly RagOptions _rag = rag.Value;

    private static RedisKey TrackingKey(string sessionId) => $"user:{sessionId}";

    private static RedisKey ChatKey(string sessionId) => $"session:{sessionId}:chats";

    private IDatabase Db => redis.GetDatabase();

    public async Task InitializeTrackingAsync(string sessionId, int uploadedCount, CancellationToken ct)
    {
        var key = TrackingKey(sessionId);
        await Db.HashSetAsync(key, [
            new HashEntry("uploaded_pdf", uploadedCount),
            new HashEntry("processed_pdf", 0),
            new HashEntry("failed_pdf", 0),
        ]);
        await Db.KeyExpireAsync(key, TimeSpan.FromSeconds(_rag.SessionTrackingTtlSeconds));
    }

    public async Task<long> MarkProcessedAsync(string sessionId, CancellationToken ct)
    {
        var key = TrackingKey(sessionId);
        var count = await Db.HashIncrementAsync(key, "processed_pdf", 1);
        await Db.KeyExpireAsync(key, TimeSpan.FromSeconds(_rag.SessionTrackingTtlSeconds));
        return count;
    }

    public async Task MarkFailedAsync(string sessionId, string error, CancellationToken ct)
    {
        var key = TrackingKey(sessionId);
        await Db.HashIncrementAsync(key, "failed_pdf", 1);
        await Db.HashSetAsync(key, "last_error", error);
        await Db.KeyExpireAsync(key, TimeSpan.FromSeconds(_rag.SessionTrackingTtlSeconds));
    }

    public async Task<SessionStatus> GetStatusAsync(string sessionId, CancellationToken ct)
    {
        var entries = await Db.HashGetAllAsync(TrackingKey(sessionId));
        if (entries.Length == 0)
        {
            // The Node service returned "success" for an unknown session here (0 == 0). Report it honestly.
            return new SessionStatus(SessionState.Unknown, 0, 0, 0, null);
        }

        var map = entries.ToDictionary(e => (string)e.Name!, e => e.Value);
        var uploaded = ReadInt(map, "uploaded_pdf");
        var processed = ReadInt(map, "processed_pdf");
        var failed = ReadInt(map, "failed_pdf");
        map.TryGetValue("last_error", out var error);

        var state = (processed + failed) >= uploaded && uploaded > 0
            ? (failed > 0 ? SessionState.Failed : SessionState.Success)
            : SessionState.Pending;

        return new SessionStatus(state, uploaded, processed, failed, failed > 0 ? error.ToString() : null);
    }

    public async Task<IReadOnlyList<ChatTurn>> GetHistoryAsync(string sessionId, CancellationToken ct)
    {
        var values = await Db.ListRangeAsync(ChatKey(sessionId), 0, -1);
        return values
            .Where(v => v.HasValue)
            .Select(v => JsonSerializer.Deserialize<StoredTurn>((string)v!))
            .Where(t => t is not null)
            .Select(t => new ChatTurn(t!.UserQuestion, t.AssistantAnswer))
            .ToList();
    }

    public async Task AppendTurnAsync(string sessionId, ChatTurn turn, CancellationToken ct)
    {
        var key = ChatKey(sessionId);
        var json = JsonSerializer.Serialize(new StoredTurn(turn.UserQuestion, turn.AssistantAnswer));
        await Db.ListRightPushAsync(key, json);
        await Db.KeyExpireAsync(key, TimeSpan.FromSeconds(_rag.ChatHistoryTtlSeconds));
    }

    private static int ReadInt(IReadOnlyDictionary<string, RedisValue> map, string field) =>
        map.TryGetValue(field, out var value) && int.TryParse((string?)value, out var parsed) ? parsed : 0;

    private sealed record StoredTurn(
        [property: JsonPropertyName("user_question")] string UserQuestion,
        [property: JsonPropertyName("assistant_answer")] string AssistantAnswer);
}

/// <summary>Job queue on a Redis list (LPUSH producer, RPOP consumer: FIFO). Replaces BullMQ.</summary>
public sealed class RedisJobQueue(IConnectionMultiplexer redis, IOptions<RedisOptions> options) : IJobQueue
{
    private readonly RedisKey _queue = options.Value.JobQueueKey;

    public async Task EnqueueAsync(ProcessingJob job, CancellationToken ct)
    {
        await redis.GetDatabase().ListLeftPushAsync(_queue, JsonSerializer.Serialize(job));
    }

    public async Task<ProcessingJob?> DequeueAsync(CancellationToken ct)
    {
        var value = await redis.GetDatabase().ListRightPopAsync(_queue);
        if (!value.HasValue)
        {
            return null;
        }

        return JsonSerializer.Deserialize<ProcessingJob>((string)value!);
    }
}
