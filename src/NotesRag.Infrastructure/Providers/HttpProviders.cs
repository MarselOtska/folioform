using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;

namespace NotesRag.Infrastructure.Providers;

/// <summary>
/// Embeddings from a Hugging Face text-embeddings-inference server (POST /embed).
/// Replaces HuggingFaceEmbeddings / sentence-transformers running inside the Python process.
/// </summary>
public sealed class TeiEmbeddingProvider(HttpClient http, IOptions<EmbeddingOptions> options) : IEmbeddingProvider
{
    private const int BatchSize = 32;

    private readonly Uri _endpoint = new(new Uri(options.Value.BaseUrl.TrimEnd('/') + "/"), "embed");

    public async Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var all = new List<float[]>(texts.Count);
        for (var offset = 0; offset < texts.Count; offset += BatchSize)
        {
            var batch = texts.Skip(offset).Take(BatchSize).ToArray();
            all.AddRange(await EmbedBatchAsync(batch, ct));
        }

        return all;
    }

    public async Task<float[]> EmbedQueryAsync(string text, CancellationToken ct)
    {
        var vectors = await EmbedBatchAsync([text], ct);
        return vectors[0];
    }

    private async Task<float[][]> EmbedBatchAsync(string[] inputs, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(_endpoint, new { inputs }, ct);
        response.EnsureSuccessStatusCode();
        var vectors = await response.Content.ReadFromJsonAsync<float[][]>(ct)
            ?? throw new InvalidOperationException("Embedding server returned an empty body.");

        if (vectors.Length != inputs.Length)
        {
            throw new InvalidOperationException("Embedding server returned a different number of vectors than inputs.");
        }

        return vectors;
    }
}

/// <summary>Jina rerank API (POST /rerank). Same request shape as rereanker.py.</summary>
public sealed class JinaReranker(HttpClient http, IOptions<RerankerOptions> options) : IReranker
{
    private readonly RerankerOptions _options = options.Value;

    public async Task<IReadOnlyList<string>> RerankAsync(string query, IReadOnlyList<string> documents, int topN, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("Reranker:ApiKey is missing.");
        }

        if (documents.Count == 0)
        {
            return [];
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.BaseUrl.TrimEnd('/') + "/"), "rerank"))
        {
            Content = JsonContent.Create(new
            {
                model = _options.Model,
                query,
                documents,
                top_n = Math.Min(topN, documents.Count),
                return_documents = false,
            }),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);

        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<RerankResponse>(ct)
            ?? throw new InvalidOperationException("Reranker returned an empty body.");

        // Keep the reranker's order; drop non-positive relevance like the Python code did.
        return body.Results
            .Where(r => r.RelevanceScore > 0 && r.Index >= 0 && r.Index < documents.Count)
            .Select(r => documents[r.Index])
            .ToList();
    }

    private sealed record RerankResponse(
        [property: JsonPropertyName("results")] List<RerankResult> Results);

    private sealed record RerankResult(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("relevance_score")] double RelevanceScore);
}

/// <summary>
/// Groq chat completions via its OpenAI-compatible HTTP API. Replaces ChatGroq + create_agent.
/// The agent in LangChain was a single model call with a system prompt, so this is a direct call.
/// </summary>
public sealed class GroqChatClient(HttpClient http, IOptions<LlmOptions> options) : ILlmClient
{
    private readonly LlmOptions _options = options.Value;

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct) =>
        SendAsync(systemPrompt, userPrompt, jsonMode: false, ct);

    public Task<string> CompleteJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct) =>
        SendAsync(systemPrompt, userPrompt, jsonMode: true, ct);

    private async Task<string> SendAsync(string systemPrompt, string userPrompt, bool jsonMode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("Llm:ApiKey is missing.");
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = _options.Model,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
        };

        if (jsonMode)
        {
            payload["response_format"] = new { type = "json_object" };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.BaseUrl.TrimEnd('/') + "/"), "chat/completions"))
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);

        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<ChatResponse>(ct)
            ?? throw new InvalidOperationException("LLM returned an empty body.");

        return body.Choices.FirstOrDefault()?.Message.Content
            ?? throw new InvalidOperationException("LLM returned no choices.");
    }

    private sealed record ChatResponse(
        [property: JsonPropertyName("choices")] List<ChatChoice> Choices);

    private sealed record ChatChoice(
        [property: JsonPropertyName("message")] ChatMessage Message);

    private sealed record ChatMessage(
        [property: JsonPropertyName("content")] string Content);
}
