using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Documents;
using NotesRag.Core.Options;
using NotesRag.Core.Rag;
using NotesRag.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddNotesRag(builder.Configuration);

var storage = builder.Configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>() ?? new StorageOptions();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = storage.MaxFileBytes * 4 + 1024 * 1024);
builder.Services.Configure<FormOptions>(o =>
{
    // 3 notes + 1 syllabus PDFs, plus multipart overhead.
    o.MultipartBodyLengthLimit = storage.MaxFileBytes * 4 + 1024 * 1024;
});

var corsOrigins = (builder.Configuration["CORS_ORIGINS"] ?? string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (corsOrigins.Length > 0)
    {
        p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod();
    }
}));

var app = builder.Build();
app.UseCors();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

// Same paths as the Express gateway, so the existing React frontend works unchanged.
app.MapPost("/express/upload", UploadAsync);
app.MapGet("/express/result/{sessionId}", ResultAsync);
app.MapPost("/api/chat", ChatAsync);

app.Run();

static async Task<IResult> UploadAsync(
    HttpRequest request,
    ISessionStore sessions,
    IJobQueue queue,
    IFileStorage storage,
    IOptions<StorageOptions> storageOptions,
    ILogger<Program> logger,
    CancellationToken ct)
{
    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "multipart/form-data is required" });
    }

    var form = await request.ReadFormAsync(ct);
    var sessionId = form["session_id"].ToString();
    var question = form["question"].ToString().Trim();
    var advanced = string.Equals(form["enable_advance_text_detection"], "true", StringComparison.OrdinalIgnoreCase);

    if (!SessionIdPattern().IsMatch(sessionId))
    {
        return Results.BadRequest(new { error = "A valid session_id is required." });
    }

    if (string.IsNullOrWhiteSpace(question))
    {
        return Results.BadRequest(new { error = "A question is required." });
    }

    var notes = form.Files.GetFiles("notes_pdfs");
    var syllabus = form.Files.GetFiles("syllabus_pdf");

    if (notes.Count + syllabus.Count == 0)
    {
        return Results.BadRequest(new { error = "No files uploaded." });
    }

    if (notes.Count > 3 || syllabus.Count > 1)
    {
        return Results.BadRequest(new { error = "Upload at most 3 notes files and 1 syllabus file." });
    }

    var max = storageOptions.Value.MaxFileBytes;
    var files = notes.Concat(syllabus).ToList();
    foreach (var file in files)
    {
        if (!SupportedDocuments.IsSupported(file.FileName))
        {
            return Results.BadRequest(new
            {
                error = $"Unsupported file type '{SupportedDocuments.Extension(file.FileName)}' for '{file.FileName}'. "
                    + $"Supported: {string.Join(", ", SupportedDocuments.Extensions)}.",
            });
        }

        if (file.Length > max)
        {
            return Results.BadRequest(new { error = $"'{file.FileName}' exceeds the {max / (1024 * 1024)} MB limit." });
        }
    }

    await sessions.InitializeTrackingAsync(sessionId, files.Count, ct);

    foreach (var file in files)
    {
        var key = $"upload/{sessionId}/{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{SafeFileName(file.FileName)}";
        try
        {
            await using var stream = file.OpenReadStream();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            await storage.UploadAsync(key, buffer.ToArray(), SupportedDocuments.ContentTypeFor(file.FileName), ct);

            await queue.EnqueueAsync(new ProcessingJob(
                Guid.NewGuid().ToString("N"),
                sessionId,
                question,
                advanced,
                file.FileName,
                key), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Count it as failed so the status poll ends with an error instead of waiting for the TTL.
            logger.LogError(ex, "Could not store or queue {FileName} for session {SessionId}", file.FileName, sessionId);
            await sessions.MarkFailedAsync(sessionId, $"{file.FileName}: upload failed", ct);
            return Results.Json(
                new { error = $"Could not store '{file.FileName}'. Please try again." },
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    return Results.Ok(new { message = "success", session_id = sessionId });
}

static async Task<IResult> ResultAsync(string sessionId, ISessionStore sessions, CancellationToken ct)
{
    var status = await sessions.GetStatusAsync(sessionId, ct);
    return status.State switch
    {
        SessionState.Unknown => Results.NotFound(new { status = "unknown" }),
        SessionState.Success => Results.Ok(new { status = "success" }),
        SessionState.Failed => Results.Ok(new { status = "failed", error = status.Error ?? "Document processing failed." }),
        _ => Results.Ok(new { status = "pending", uploaded = status.Uploaded, processed = status.Processed }),
    };
}

static async Task<IResult> ChatAsync(ChatRequest body, RagService rag, ILogger<Program> logger, CancellationToken ct)
{
    if (string.IsNullOrWhiteSpace(body.SessionId) || string.IsNullOrWhiteSpace(body.Question))
    {
        return Results.BadRequest(new { error = "session_id and question are required" });
    }

    try
    {
        var answer = await rag.AnswerAsync(body.SessionId, body.Question, ct);
        return Results.Ok(new { question = body.Question, answer });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        logger.LogError(ex, "Chat failed for session {SessionId}", body.SessionId);
        return Results.Json(
            new { question = body.Question, answer = (string?)null, error = "Failed to generate an answer. Please try again." },
            statusCode: StatusCodes.Status500InternalServerError);
    }
}

static string SafeFileName(string name) =>
    Regex.Replace(Path.GetFileName(name), @"[^A-Za-z0-9._-]", "_");

partial class Program
{
    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex SessionIdPattern();
}

public sealed record ChatRequest(
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("question")] string Question);
