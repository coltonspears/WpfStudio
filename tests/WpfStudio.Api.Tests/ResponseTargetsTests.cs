using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;

namespace WpfStudio.Api.Tests;

/// <summary>The header names and JSON paths a test's target box suggests from the last response.</summary>
public sealed class ResponseTargetsTests
{
    private const string Document = """
        { "items": [ { "id": 1, "name": "a" }, { "id": 2, "extra": true } ],
          "odd name": { "it's": true }, "meta": { "next": null }, "empty": [] }
        """;

    [Fact]
    public void PathsFollowTheDocumentAndTakeEachArrayFirstItem()
    {
        var paths = ResponseTargets.JsonPathsOf(Document);

        Assert.Equal(["$.items", "$.items[0]", "$.items[0].id", "$.items[0].name", "$['odd name']", "$['odd name']['it\\'s']", "$.meta", "$.meta.next", "$.empty"], paths);
        // Each one selects a value, so a test made from it finds what was suggested.
        using var document = JsonDocument.Parse(Document);
        Assert.All(paths, path => Assert.Single(JsonPath.Parse(path).Select(document.RootElement)));
    }

    [Fact]
    public void ARootArrayAndScalarsHaveTheirPaths()
    {
        Assert.Equal(["$[0]", "$[0].a"], ResponseTargets.JsonPathsOf("""[ { "a": 1 }, { "b": 2 } ]"""));
        Assert.Empty(ResponseTargets.JsonPathsOf("42"));
        Assert.Empty(ResponseTargets.JsonPathsOf(""));
    }

    [Fact]
    public void PathsAreBoundedInCountAndDepth()
    {
        var wide = "{" + string.Join(",", Enumerable.Range(0, 1000).Select(index => $"\"p{index}\": {index}")) + "}";
        Assert.Equal(ResponseTargets.MaxPaths, ResponseTargets.JsonPathsOf(wide).Count);

        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 20)) + "1" + new string('}', 20);
        var paths = ResponseTargets.JsonPathsOf(deep);
        Assert.Equal(ResponseTargets.MaxDepth, paths.Count);
        Assert.Equal("$" + string.Concat(Enumerable.Repeat(".a", ResponseTargets.MaxDepth)), paths[^1]);
    }

    [Fact]
    public void ACutOffOrBrokenBodyKeepsThePathsReadBeforeTheFault()
    {
        Assert.Equal(["$.first", "$.second"], ResponseTargets.JsonPathsOf("""{ "first": 1, "second": { "third": """));
        Assert.Empty(ResponseTargets.JsonPathsOf("<html>not json</html>"));
    }

    [Fact]
    public void HeaderNamesAreListedOnceInOrderAndJsonOnlyForAJsonBody()
    {
        var response = new ApiResponse
        {
            Headers = [new KeyValue { Key = "Content-Type", Value = "application/json" }, new KeyValue { Key = "x-trace" }, new KeyValue { Key = "content-type" }, new KeyValue { Key = " " }],
            Text = """{ "ok": true }""",
            IsJson = true,
        };

        var targets = ResponseTargets.From(response);
        Assert.Equal(["Content-Type", "x-trace"], targets.HeaderNames);
        Assert.Equal(["$.ok"], targets.JsonPaths);
        Assert.Empty(ResponseTargets.From(new ApiResponse { Text = """{ "ok": true }""", IsJson = false }).JsonPaths);
    }
}
