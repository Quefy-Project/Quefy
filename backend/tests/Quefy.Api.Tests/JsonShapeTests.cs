using System.Text.Json.Nodes;
using Quefy.Application.Ai;
using Quefy.Infrastructure.External;

namespace Quefy.Api.Tests;

public class JsonShapeTests
{
    [Theory]
    [InlineData("""{"count":3}""")]
    [InlineData("```json\n{\"count\":3}\n```")]
    [InlineData("Sure! Here it is:\n{\"count\":3}\nHope that helps.")]
    [InlineData("<think>count the r's</think>{\"count\":3}")]
    public void Extract_finds_the_object(string content)
    {
        var json = JsonShape.Extract(content);

        Assert.NotNull(json);
        Assert.Equal(3, json["count"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("There are **3** r's in strawberry.")]
    public void Extract_returns_null_without_json(string? content) => Assert.Null(JsonShape.Extract(content));

    [Fact]
    public void Normalize_repairs_loose_judge_output()
    {
        var reply = JsonNode.Parse("""
            { "Results": [ { "id": "t0", "score": "87", "reason": "Fits" }, { "ID": "t1", "score": 41.6, "reason": "Too slow", "extra": 1 } ] }
            """);
        var errors = new List<string>();

        var shaped = JsonShape.Normalize(reply, JsonNode.Parse(AiPrompts.JudgeSchema)!, errors);

        Assert.Empty(errors);
        var results = shaped!["results"]!.AsArray();
        Assert.Equal(87, results[0]!["score"]!.GetValue<long>());
        Assert.Equal(42, results[1]!["score"]!.GetValue<long>());
        Assert.Equal("t1", results[1]!["id"]!.GetValue<string>());
        Assert.Null(results[1]!["extra"]);
    }

    [Fact]
    public void Normalize_fills_missing_nullables_and_lists()
    {
        var reply = JsonNode.Parse("""{ "valid": true, "name": "Late Night", "summary": "Smooth.", "energy": { "min": 0.2, "max": "0.5" }, "yearFrom": "n/a" }""");
        var errors = new List<string>();

        var shaped = JsonShape.Normalize(reply, JsonNode.Parse(AiPrompts.CompileSchema)!, errors);

        Assert.Empty(errors);
        Assert.Null(shaped!["valence"]);
        Assert.True(shaped.AsObject().ContainsKey("valence"));
        Assert.Empty(shaped["includeGenres"]!.AsArray());
        Assert.Null(shaped["yearFrom"]);
        Assert.Equal(0.5, shaped["energy"]!["max"]!.GetValue<double>());
    }

    [Fact]
    public void Normalize_reports_what_cannot_be_repaired()
    {
        var reply = JsonNode.Parse("""{ "results": [ { "id": "t0", "score": "great" } ] }""");
        var errors = new List<string>();

        JsonShape.Normalize(reply, JsonNode.Parse(AiPrompts.JudgeSchema)!, errors);

        Assert.Contains("$.results[0].score must be integer", errors);
        Assert.Contains("$.results[0].reason is required", errors);
    }
}
