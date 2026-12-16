using NotesRag.Core.Rag;
using Xunit;

namespace NotesRag.Tests;

public class TextChunkerTests
{
    [Fact]
    public void Empty_or_whitespace_produces_no_chunks()
    {
        Assert.Empty(TextChunker.Split("", 1000, 150));
        Assert.Empty(TextChunker.Split("   \n\n  ", 1000, 150));
    }

    [Fact]
    public void Short_text_stays_one_chunk()
    {
        var chunks = TextChunker.Split("A short note about recursion.", 1000, 150);
        Assert.Equal(["A short note about recursion."], chunks);
    }

    [Fact]
    public void Long_text_is_split_within_the_size_limit_and_keeps_every_word()
    {
        var words = Enumerable.Range(1, 600).Select(i => $"word{i}").ToArray();
        var text = string.Join(' ', words);

        var chunks = TextChunker.Split(text, 1000, 150);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= 1000, $"chunk too long: {c.Length}"));

        var joined = string.Join(' ', chunks);
        foreach (var word in words)
        {
            Assert.Contains(word, joined);
        }
    }

    [Fact]
    public void Consecutive_chunks_overlap()
    {
        var text = string.Join(' ', Enumerable.Range(1, 400).Select(i => $"token{i:D4}"));

        var chunks = TextChunker.Split(text, 500, 100);

        Assert.True(chunks.Count >= 3);
        for (var i = 0; i + 1 < chunks.Count; i++)
        {
            var tail = chunks[i].Split(' ').Last();
            Assert.Contains(tail, chunks[i + 1]);
        }
    }

    [Fact]
    public void Overlap_must_be_smaller_than_chunk_size()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextChunker.Split("abc", 100, 100));
    }
}
