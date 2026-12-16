using System.IO;

namespace NotesRag.Core.Documents;

/// <summary>The single list of accepted upload types. The API validates against it; the frontend mirrors it.</summary>
public static class SupportedDocuments
{
    private static readonly IReadOnlyDictionary<string, string> ContentTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        [".txt"] = "text/plain",
        [".md"] = "text/markdown",
        [".markdown"] = "text/markdown",
        [".csv"] = "text/csv",
        [".html"] = "text/html",
        [".htm"] = "text/html",
    };

    public static IReadOnlyCollection<string> Extensions => ContentTypes.Keys.OrderBy(k => k).ToArray();

    public static string Extension(string fileName) => Path.GetExtension(fileName).ToLowerInvariant();

    public static bool IsSupported(string fileName) => ContentTypes.ContainsKey(Extension(fileName));

    public static string ContentTypeFor(string fileName) =>
        ContentTypes.TryGetValue(Extension(fileName), out var type) ? type : "application/octet-stream";
}
