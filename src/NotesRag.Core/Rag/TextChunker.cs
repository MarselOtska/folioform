namespace NotesRag.Core.Rag;

/// <summary>
/// Character-based recursive splitter with overlap. Same idea as LangChain's
/// RecursiveCharacterTextSplitter (separators "\n\n", "\n", " ", ""), which the Python
/// service used via langchain-text-splitters.
/// </summary>
public static class TextChunker
{
    private static readonly string[] Separators = ["\n\n", "\n", " ", string.Empty];

    public static IReadOnlyList<string> Split(string text, int chunkSize, int chunkOverlap)
    {
        if (chunkSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSize));
        }

        if (chunkOverlap < 0 || chunkOverlap >= chunkSize)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkOverlap), "Overlap must be >= 0 and < chunk size.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return SplitRecursive(text, chunkSize, chunkOverlap, 0)
            .Where(chunk => !string.IsNullOrWhiteSpace(chunk))
            .ToList();
    }

    private static List<string> SplitRecursive(string text, int chunkSize, int chunkOverlap, int separatorIndex)
    {
        var separator = Separators[separatorIndex];
        var pieces = separator.Length == 0
            ? text.Select(c => c.ToString()).ToList()
            : text.Split(separator).ToList();

        var result = new List<string>();
        var pending = new List<string>();

        foreach (var piece in pieces)
        {
            if (piece.Length < chunkSize)
            {
                pending.Add(piece);
                continue;
            }

            if (pending.Count > 0)
            {
                result.AddRange(Merge(pending, separator, chunkSize, chunkOverlap));
                pending.Clear();
            }

            if (separatorIndex + 1 >= Separators.Length)
            {
                // Cannot split further; keep the oversize piece rather than drop text.
                result.Add(piece);
            }
            else
            {
                result.AddRange(SplitRecursive(piece, chunkSize, chunkOverlap, separatorIndex + 1));
            }
        }

        if (pending.Count > 0)
        {
            result.AddRange(Merge(pending, separator, chunkSize, chunkOverlap));
        }

        return result;
    }

    private static List<string> Merge(List<string> pieces, string separator, int chunkSize, int chunkOverlap)
    {
        var chunks = new List<string>();
        var current = new List<string>();
        var total = 0;

        foreach (var piece in pieces)
        {
            var joinCost = current.Count > 0 ? separator.Length : 0;

            if (current.Count > 0 && total + joinCost + piece.Length > chunkSize)
            {
                chunks.Add(string.Join(separator, current));

                // Drop leading pieces until we are within the overlap budget and the next piece fits.
                while (total > 0 && (total > chunkOverlap || total + separator.Length + piece.Length > chunkSize))
                {
                    total -= current[0].Length + (current.Count > 1 ? separator.Length : 0);
                    current.RemoveAt(0);
                }
            }

            current.Add(piece);
            total += piece.Length + (current.Count > 1 ? separator.Length : 0);
        }

        if (current.Count > 0)
        {
            chunks.Add(string.Join(separator, current));
        }

        return chunks;
    }
}
