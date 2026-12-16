using System.Text.Json;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Rag;
using Xunit;

namespace NotesRag.Tests;

public class QueryPlannerTests
{
    [Theory]
    [InlineData("definition", QueryCategory.Definition)]
    [InlineData("defination", QueryCategory.Definition)] // spelling used by the original Literal type
    [InlineData("list", QueryCategory.List)]
    [InlineData("explain", QueryCategory.Explain)]
    [InlineData("difference", QueryCategory.Difference)]
    [InlineData("code", QueryCategory.Code)]
    [InlineData("something else", QueryCategory.Other)]
    public void Parses_category_from_json(string value, QueryCategory expected)
    {
        Assert.Equal(expected, QueryPlanner.ParseCategory($"{{\"category\":\"{value}\"}}"));
    }

    [Fact]
    public void Missing_category_falls_back_to_other()
    {
        Assert.Equal(QueryCategory.Other, QueryPlanner.ParseCategory("{}"));
    }

    [Theory]
    [InlineData(QueryCategory.Definition, 2)]
    [InlineData(QueryCategory.List, 2)]
    [InlineData(QueryCategory.Explain, 5)]
    [InlineData(QueryCategory.Difference, 2)]
    [InlineData(QueryCategory.Code, 4)]
    [InlineData(QueryCategory.Other, 3)]
    public void Top_k_matches_original_mapping(QueryCategory category, int expected)
    {
        Assert.Equal(expected, QueryPlanner.TopK(category));
    }

    [Fact]
    public void Malformed_json_throws_so_the_caller_can_fall_back()
    {
        Assert.ThrowsAny<JsonException>(() => QueryPlanner.ParseCategory("not json"));
    }
}
