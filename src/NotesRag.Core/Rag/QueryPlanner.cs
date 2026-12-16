using System.Text.Json;
using NotesRag.Core.Abstractions;

namespace NotesRag.Core.Rag;

/// <summary>
/// Classifies a question and picks how many reranked chunks to keep.
/// Mirrors VectorStore.search in the Python service: defination/list/difference -> 2,
/// explain -> 5, code -> 4, anything else -> 3.
/// </summary>
public static class QueryPlanner
{
    public const string ClassifierSystemPrompt =
        """
        You classify a student's question about study notes into exactly one category.
        Respond with a JSON object of the form {"category": "<value>"} and nothing else.
        Allowed values: "definition", "list", "explain", "difference", "code".
        Use "definition" for requests for a meaning, "list" for enumerations, "explain" for
        explanations or working principles, "difference" for comparisons, "code" for programming questions.
        """;

    public static QueryCategory ParseCategory(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("category", out var value) || value.ValueKind != JsonValueKind.String)
        {
            return QueryCategory.Other;
        }

        return value.GetString()?.Trim().ToLowerInvariant() switch
        {
            "definition" or "defination" => QueryCategory.Definition,
            "list" => QueryCategory.List,
            "explain" => QueryCategory.Explain,
            "difference" => QueryCategory.Difference,
            "code" => QueryCategory.Code,
            _ => QueryCategory.Other,
        };
    }

    public static int TopK(QueryCategory category) => category switch
    {
        QueryCategory.Definition => 2,
        QueryCategory.List => 2,
        QueryCategory.Explain => 5,
        QueryCategory.Difference => 2,
        QueryCategory.Code => 4,
        _ => 3,
    };
}
