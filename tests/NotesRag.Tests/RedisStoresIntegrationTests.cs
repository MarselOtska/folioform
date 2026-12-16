using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;
using NotesRag.Infrastructure.Persistence;
using StackExchange.Redis;
using Xunit;

namespace NotesRag.Tests;

/// <summary>Runs only when NOTESRAG_REDIS is set (e.g. 127.0.0.1:16379).</summary>
public class RedisStoresIntegrationTests
{
    [Fact]
    public async Task Status_moves_from_pending_to_success_and_queue_is_fifo()
    {
        var connection = Environment.GetEnvironmentVariable("NOTESRAG_REDIS");
        if (string.IsNullOrWhiteSpace(connection))
        {
            return;
        }

        var mux = await ConnectionMultiplexer.ConnectAsync(connection);
        var queueKey = $"itest:queue:{Guid.NewGuid():N}";
        var sessionId = $"itest-{Guid.NewGuid():N}";
        var sessions = new RedisSessionStore(mux, Options.Create(new RagOptions()));
        var queue = new RedisJobQueue(mux, Options.Create(new RedisOptions { JobQueueKey = queueKey }));

        try
        {
            await sessions.InitializeTrackingAsync(sessionId, 2, default);
            Assert.Equal(SessionState.Pending, (await sessions.GetStatusAsync(sessionId, default)).State);

            await sessions.MarkProcessedAsync(sessionId, default);
            Assert.Equal(SessionState.Pending, (await sessions.GetStatusAsync(sessionId, default)).State);

            await sessions.MarkProcessedAsync(sessionId, default);
            var done = await sessions.GetStatusAsync(sessionId, default);
            Assert.Equal(SessionState.Success, done.State);
            Assert.Equal(2, done.Processed);

            Assert.Equal(SessionState.Unknown, (await sessions.GetStatusAsync($"missing-{sessionId}", default)).State);

            await sessions.InitializeTrackingAsync(sessionId + "-f", 1, default);
            await sessions.MarkFailedAsync(sessionId + "-f", "a.pdf: boom", default);
            var failed = await sessions.GetStatusAsync(sessionId + "-f", default);
            Assert.Equal(SessionState.Failed, failed.State);
            Assert.Equal("a.pdf: boom", failed.Error);

            var first = new ProcessingJob("1", sessionId, "q", false, "a.pdf", "k1");
            var second = new ProcessingJob("2", sessionId, "q", true, "b.pdf", "k2");
            await queue.EnqueueAsync(first, default);
            await queue.EnqueueAsync(second, default);
            Assert.Equal("1", (await queue.DequeueAsync(default))?.JobId);
            Assert.Equal("2", (await queue.DequeueAsync(default))?.JobId);
            Assert.Null(await queue.DequeueAsync(default));
        }
        finally
        {
            var db = mux.GetDatabase();
            await db.KeyDeleteAsync([$"user:{sessionId}", $"user:{sessionId}-f", queueKey]);
            await mux.CloseAsync();
        }
    }
}
