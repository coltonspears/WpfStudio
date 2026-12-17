using System.Text;
using System.Text.Json;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;

namespace WpfStudio.Api.Tests;

public sealed class JsonPathTests
{
    private const string Document = """
        { "items": [ { "id": 1, "name": "a", "tags": ["x"] }, { "id": 2, "name": "b", "tags": [] } ],
          "odd name": { "it's": true }, "meta": { "id": 99, "next": null } }
        """;

    private static string[] Select(string path)
    {
        using var document = JsonDocument.Parse(Document);
        return JsonPath.Parse(path).Select(document.RootElement).Select(element => element.GetRawText()).ToArray();
    }

    [Theory]
    [InlineData("$.items[0].id", "1")]
    [InlineData("items[1].name", "\"b\"")]
    [InlineData("$['items'][-1]['id']", "2")]
    [InlineData("$[\"odd name\"]['it\\'s']", "true")]
    [InlineData("$.meta.next", "null")]
    public void DefinitePathsSelectOneValue(string path, string expected)
    {
        Assert.Equal([expected], Select(path));
        Assert.True(JsonPath.Parse(path).IsDefinite);
    }

    [Fact]
    public void WildcardsAndRecursiveDescentSelectEveryMatchInDocumentOrder()
    {
        Assert.Equal(["1", "2"], Select("$.items[*].id"));
        Assert.Equal(["1", "2", "99"], Select("$..id"));
        Assert.Equal(["99", "null"], Select("$.meta.*"));
        Assert.False(JsonPath.Parse("$..id").IsDefinite);
        Assert.Empty(Select("$.items[5].id"));
        Assert.Empty(Select("$.missing.deeper"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("$.items[0:2]")]
    [InlineData("$.items[?(@.id)]")]
    [InlineData("$.items.[0]")]
    [InlineData("$.items[0")]
    [InlineData("$['unclosed]")]
    [InlineData("$.")]
    public void UnsupportedOrBrokenPathsSayWhatIsWrong(string path)
    {
        Assert.False(JsonPath.TryParse(path, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void PathsAreSpelledTheWayTheTreeWritesThemAndAsJavaScript()
    {
        Assert.Equal("$.items[0]['odd name']", JsonPath.Parse("items[0][\"odd name\"]").Text);
        Assert.Equal("$..id", JsonPath.Parse("$..id").Text);
        Assert.Equal("$.a['b\\'c']", JsonPath.Child("$.a", "b'c"));
        Assert.Equal("json.items[0][\"odd name\"]", JsonPath.Parse("$.items[0]['odd name']").ToJavaScript("json"));
        Assert.Null(JsonPath.Parse("$.items[-1]").ToJavaScript("json"));
        Assert.Null(JsonPath.Parse("$..id").ToJavaScript("json"));
    }

    [Fact]
    public void AWildcardOverAHugeArrayStopsAtTheLimit()
    {
        var json = "[" + string.Join(",", Enumerable.Range(0, JsonPath.MaxMatches + 50)) + "]";
        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonPath.MaxMatches, JsonPath.Parse("$[*]").Select(document.RootElement).Count);
    }
}

public sealed class ResponseChecksTests
{
    private static ApiResponse Response(string body, int status = 200, long milliseconds = 120, params (string Name, string Value)[] headers) => new()
    {
        StatusCode = status, ReasonPhrase = status == 200 ? "OK" : "Not Found", ElapsedMilliseconds = milliseconds,
        Body = Encoding.UTF8.GetBytes(body), Text = body, Headers = headers.Select(header => new KeyValue(header.Name, header.Value)).ToList(),
    };

    private static TestResult Run(ResponseTest test, ApiResponse response, VariableResolver? variables = null) =>
        Assert.Single(ResponseChecks.Evaluate(new ApiRequest { Tests = [test] }, response, variables ?? VariableResolver.Empty).Tests);

    private static ResponseTest Json(string path, TestOperator op, string expected = "") => new() { Subject = TestSubject.JsonValue, Target = path, Operator = op, Expected = expected };

    private const string Body = """{ "id": 7, "price": 12.50, "name": "Rex", "tags": ["a","b"], "owner": { "name": "Ann" }, "gone": null, "ok": true }""";

    [Theory]
    [InlineData(TestOperator.Equals, "200", true)]
    [InlineData(TestOperator.Equals, "201", false)]
    [InlineData(TestOperator.NotEquals, "404", true)]
    [InlineData(TestOperator.OneOf, "201, 2xx", true)]
    [InlineData(TestOperator.OneOf, "4xx 500", false)]
    [InlineData(TestOperator.IsSuccess, "", true)]
    [InlineData(TestOperator.LessThan, "300", true)]
    [InlineData(TestOperator.Equals, "two hundred", false)]
    public void StatusTests(TestOperator op, string expected, bool passes)
    {
        var result = Run(new ResponseTest { Subject = TestSubject.Status, Operator = op, Expected = expected }, Response("{}"));
        Assert.Equal(passes, result.Passed);
        Assert.Equal("200", result.Actual);
        Assert.Equal(passes, result.Message.Length == 0);
    }

    [Fact]
    public void ResponseTimeHeaderAndBodyTests()
    {
        var response = Response("Hello, World", headers: [("Content-Type", "application/json; charset=utf-8"), ("X-Rate", "10")]);
        Assert.True(Run(new ResponseTest { Subject = TestSubject.ResponseTime, Operator = TestOperator.LessThan, Expected = "500" }, response).Passed);
        var slow = Run(new ResponseTest { Subject = TestSubject.ResponseTime, Operator = TestOperator.LessThan, Expected = "100" }, response);
        Assert.False(slow.Passed);
        Assert.Equal("Response time is below 100 ms", slow.Description);
        Assert.Equal("120 ms", slow.Actual);

        Assert.True(Run(new ResponseTest { Subject = TestSubject.Header, Target = "content-type", Operator = TestOperator.Contains, Expected = "JSON" }, response).Passed);
        Assert.True(Run(new ResponseTest { Subject = TestSubject.Header, Target = "X-Rate", Operator = TestOperator.Equals, Expected = "10" }, response).Passed);
        Assert.True(Run(new ResponseTest { Subject = TestSubject.Header, Target = "X-Missing", Operator = TestOperator.NotExists }, response).Passed);
        Assert.False(Run(new ResponseTest { Subject = TestSubject.Header, Target = "X-Missing", Operator = TestOperator.Exists }, response).Passed);
        Assert.True(Run(new ResponseTest { Subject = TestSubject.Header, Target = "X-Rate", Operator = TestOperator.Matches, Expected = @"^\d+$" }, response).Passed);

        Assert.True(Run(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "World" }, response).Passed);
        Assert.False(Run(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "world" }, response).Passed);
        Assert.True(Run(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.NotContains, Expected = "error" }, response).Passed);
        Assert.True(Run(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Equals, Expected = " Hello, World\n" }, response).Passed);
        Assert.False(Run(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "" }, response).Passed);
    }

    [Theory]
    [InlineData("$.id", TestOperator.Equals, "7", true)]
    [InlineData("$.id", TestOperator.Equals, "7.0", true)]
    [InlineData("$.price", TestOperator.Equals, "12.5", true)]
    [InlineData("$.name", TestOperator.Equals, "Rex", true)]
    [InlineData("$.name", TestOperator.Equals, "\"Rex\"", true)]
    [InlineData("$.name", TestOperator.NotEquals, "Max", true)]
    [InlineData("$.ok", TestOperator.Equals, "true", true)]
    [InlineData("$.gone", TestOperator.Equals, "null", true)]
    [InlineData("$.owner", TestOperator.Equals, """{ "name" : "Ann" }""", true)]
    [InlineData("$.tags", TestOperator.Equals, """["a","b"]""", true)]
    [InlineData("$.tags", TestOperator.Contains, "b", true)]
    [InlineData("$.name", TestOperator.Contains, "e", true)]
    [InlineData("$.owner", TestOperator.Contains, "name", true)]
    [InlineData("$.tags", TestOperator.NotContains, "c", true)]
    [InlineData("$.name", TestOperator.Matches, "^R.x$", true)]
    [InlineData("$.id", TestOperator.HasType, "integer", true)]
    [InlineData("$.id", TestOperator.HasType, "number", true)]
    [InlineData("$.price", TestOperator.HasType, "integer", false)]
    [InlineData("$.tags", TestOperator.HasType, "array", true)]
    [InlineData("$.tags", TestOperator.HasLength, "2", true)]
    [InlineData("$.name", TestOperator.HasLength, "3", true)]
    [InlineData("$.id", TestOperator.HasLength, "1", false)]
    [InlineData("$.price", TestOperator.GreaterThan, "12", true)]
    [InlineData("$.price", TestOperator.LessThan, "12", false)]
    [InlineData("$.owner.name", TestOperator.Exists, "", true)]
    [InlineData("$.owner.age", TestOperator.NotExists, "", true)]
    [InlineData("$.owner.age", TestOperator.Equals, "1", false)]
    [InlineData("$..name", TestOperator.Equals, """["Rex","Ann"]""", true)]
    [InlineData("$..name", TestOperator.Contains, "Ann", true)]
    [InlineData("$.tags[*]", TestOperator.HasLength, "2", true)]
    public void JsonValueTests(string path, TestOperator op, string expected, bool passes) =>
        Assert.Equal(passes, Run(Json(path, op, expected), Response(Body)).Passed);

    [Fact]
    public void FailuresSayWhatWasFoundAndWhy()
    {
        var wrong = Run(Json("$.name", TestOperator.Equals, "Max"), Response(Body));
        Assert.Equal("Rex", wrong.Actual);
        Assert.Contains("Expected Max but $.name was Rex", wrong.Message, StringComparison.Ordinal);
        Assert.Contains("not JSON", Run(Json("$.a", TestOperator.Exists), Response("<html/>")).Message, StringComparison.Ordinal);
        Assert.Contains("not a JSON path", Run(Json("$.a[?(@)]", TestOperator.Exists), Response(Body)).Message, StringComparison.Ordinal);
        Assert.Contains("not a regular expression", Run(Json("$.name", TestOperator.Matches, "("), Response(Body)).Message, StringComparison.Ordinal);
        Assert.Contains("cannot be asked", Run(new ResponseTest { Subject = TestSubject.ResponseTime, Operator = TestOperator.Contains, Expected = "1" }, Response(Body)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void VariablesAreFilledIntoTargetsAndExpectedValues()
    {
        var variables = new VariableResolver([new KeyValue("field", "name"), new KeyValue("expected", "Rex")]);
        Assert.True(Run(Json("$.{{field}}", TestOperator.Equals, "{{expected}}"), Response(Body), variables).Passed);
    }

    [Fact]
    public void AHostilePatternTimesOutInsteadOfHangingTheClient()
    {
        var body = new string('a', 50_000) + "!";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = Run(new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Matches, Expected = @"^(\w+\s?)*$" }, Response(body));
        Assert.False(result.Passed);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    public void DisabledTestsAreSkippedAndTheSummaryCountsTheRest()
    {
        var request = new ApiRequest
        {
            Tests =
            [
                new ResponseTest { Subject = TestSubject.Status, Expected = "200" },
                new ResponseTest { Subject = TestSubject.Status, Expected = "201" },
                new ResponseTest { Subject = TestSubject.Status, Expected = "500", Enabled = false },
            ],
        };
        var outcome = ResponseChecks.Evaluate(request, Response("{}"), VariableResolver.Empty);
        Assert.Equal(2, outcome.Tests.Count);
        Assert.Equal("1 of 2 tests passed", outcome.Summary);
        Assert.False(outcome.AllPassed);
        Assert.Equal("", ResponseChecks.Evaluate(new ApiRequest(), Response("{}"), VariableResolver.Empty).Summary);
    }

    [Fact]
    public void CapturesTakeJsonValuesHeadersRegexGroupsBodiesAndStatuses()
    {
        var response = Response("""{"auth":{"token":"abc.def"},"items":[{"id":"x1"}]}""", headers: [("Location", "/items/42")]);
        var request = new ApiRequest
        {
            Captures =
            [
                new ResponseCapture { Variable = "token", Source = CaptureSource.JsonValue, Expression = "$.auth.token", Secret = true },
                new ResponseCapture { Variable = "first", Source = CaptureSource.JsonValue, Expression = "$.items[*].id" },
                new ResponseCapture { Variable = "where", Source = CaptureSource.Header, Expression = "location" },
                new ResponseCapture { Variable = "number", Source = CaptureSource.Regex, Expression = "\"id\":\"x(\\d+)\"" },
                new ResponseCapture { Variable = "status", Source = CaptureSource.Status },
                new ResponseCapture { Variable = "body", Source = CaptureSource.Body },
                new ResponseCapture { Variable = "missing", Source = CaptureSource.JsonValue, Expression = "$.nope" },
                new ResponseCapture { Variable = "", Source = CaptureSource.Status },
            ],
        };
        var outcome = ResponseChecks.Evaluate(request, response, VariableResolver.Empty);
        var values = outcome.Captures.ToDictionary(capture => capture.Capture.Variable, capture => capture);
        Assert.Equal(7, values.Count);
        Assert.Equal("abc.def", values["token"].Value);
        Assert.Equal("••••••••", values["token"].DisplayValue);
        Assert.Equal("x1", values["first"].Value);
        Assert.Equal("/items/42", values["where"].Value);
        Assert.Equal("1", values["number"].Value);
        Assert.Equal("200", values["status"].Value);
        Assert.Equal(response.Text, values["body"].Value);
        Assert.False(values["missing"].Captured);
        Assert.Contains("Nothing is at $.nope", values["missing"].Message, StringComparison.Ordinal);

        var variables = new List<KeyValue> { new("first", "old"), new("token", "old") { Secret = true, Enabled = false } };
        var applied = ResponseChecks.Apply(outcome.Captures, variables, out var changed);
        Assert.True(changed);
        Assert.Equal("x1", variables.Single(variable => variable.Key == "first").Value);
        var token = variables.Single(variable => variable.Key == "token");
        Assert.True(token.Secret && token.Enabled);
        Assert.Equal("abc.def", token.Value);
        Assert.Equal(6, variables.Count);
        Assert.True(applied.Single(capture => capture.Capture.Variable == "token").Secret);
        ResponseChecks.Apply(outcome.Captures, variables, out var again);
        Assert.False(again);
    }

    [Fact]
    public void ACapturedValueIntoAnExistingSecretStaysSecret()
    {
        var outcome = ResponseChecks.Evaluate(new ApiRequest { Captures = [new ResponseCapture { Variable = "key", Source = CaptureSource.Status }] }, Response("{}"), VariableResolver.Empty);
        var variables = new List<KeyValue> { new("key", "x") { Secret = true } };
        var applied = Assert.Single(ResponseChecks.Apply(outcome.Captures, variables, out _));
        Assert.True(applied.Secret);
        Assert.Equal("••••••••", applied.DisplayValue);
    }
}

public sealed class JsonTreeTests
{
    [Fact]
    public void TheTreeCarriesPathsTypesAndPreviews()
    {
        var root = JsonTree.Build("""{ "a b": [1, "x", { "c": null }], "n": 1.5 }""", out var error)!;
        Assert.Equal("", error);
        Assert.Equal("{ 2 properties }", root.Preview);
        var list = root.Children[0];
        Assert.Equal("$['a b']", list.Path);
        Assert.Equal("array", list.Type);
        Assert.Equal("$['a b'][2].c", list.Children[2].Children[0].Path);
        Assert.Equal("null", list.Children[2].Children[0].Value);
        Assert.Equal("\"x\"", list.Children[1].Preview);
        Assert.Equal("x", list.Children[1].Value);
        Assert.Equal("number", root.Children[1].Type);
        Assert.Equal("x", JsonTree.ValueAt("""{ "a b": [1, "x"] }""", list.Children[1].Path));
        Assert.Null(JsonTree.Build("nope", out error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void AHugeArrayIsCutShortWithAMoreRow()
    {
        var root = JsonTree.Build("[" + string.Join(",", Enumerable.Range(0, 1000)) + "]", out _)!;
        Assert.Equal(JsonTree.MaxChildren + 1, root.Children.Count);
        Assert.True(root.Children[^1].IsMore);
        Assert.Contains("800 more items", root.Children[^1].Preview, StringComparison.Ordinal);
    }
}

public sealed class GraphQLBodyTests
{
    [Fact]
    public void TheQueryAndVariablesAreSentAsTheStandardEnvelope()
    {
        var resolver = new VariableResolver([new KeyValue("id", "42")]);
        Assert.Equal("""{"query":"query { pet(id: 42) { name } }","variables":{"id":42}}""", GraphQLBody.Compose("query { pet(id: {{id}}) { name } }", """{ "id": {{id}}, }""", resolver.Resolve));
        Assert.Equal("""{"query":"{ a }"}""", GraphQLBody.Compose("{ a }", "  ", resolver.Resolve));
        Assert.Throws<ApiRequestException>(() => GraphQLBody.Compose("{ a }", "[1]", resolver.Resolve));
        Assert.Throws<ApiRequestException>(() => GraphQLBody.Compose("{ a }", "{ nope", resolver.Resolve));
        var (query, variables) = GraphQLBody.Split("""{"query":"{ a }","variables":{"x":1}}""")!.Value;
        Assert.Equal("{ a }", query);
        Assert.Contains("\"x\": 1", variables, StringComparison.Ordinal);
        Assert.Null(GraphQLBody.Split("[1]"));
    }

    [Fact]
    public async Task AGraphQLRequestIsPostedAsJson()
    {
        await using var server = new TestServer((_, _) => TestServer.Response(200, "OK", """{"data":{}}""", "Content-Type: application/json"));
        using var sender = new ApiSender(() => WpfStudio.Core.Net.ProxyConfiguration.Direct);
        var request = new ApiRequest { Method = "POST", Url = server.Address + "/graphql", BodyMode = BodyMode.GraphQL, Body = "{ pets { name } }", GraphQLVariables = """{"first":2}""" };
        await sender.SendAsync(request, null, null, CancellationToken.None);
        var received = Assert.Single(server.Requests);
        Assert.StartsWith("application/json", received.Header("Content-Type"), StringComparison.Ordinal);
        Assert.Equal("""{"query":"{ pets { name } }","variables":{"first":2}}""", received.Body);
    }
}

public sealed class EditorHelperTests
{
    [Fact]
    public void HeaderCatalogOffersValuesWhateverTheCase()
    {
        Assert.Contains("Content-Type", HeaderCatalog.Names);
        Assert.Contains("application/json", HeaderCatalog.ValuesFor(" content-type "));
        Assert.Empty(HeaderCatalog.ValuesFor("X-Unknown"));
        Assert.Empty(HeaderCatalog.ValuesFor(null));
    }

    [Fact]
    public void VariablePreviewMasksSecretsAndListsMissingNames()
    {
        var collection = new ApiCollection { Variables = [new KeyValue { Key = "host", Value = "api.example.com" }, new KeyValue { Key = "auth", Value = "Bearer {{token}}" }] };
        var environment = new ApiEnvironment { Variables = [new KeyValue { Key = "token", Value = "s3cret", Secret = true }] };

        var preview = VariablePreview.For("https://{{host}}/{{version}}/x?id={{$guid}}&a={{auth}}", collection, environment);

        Assert.NotNull(preview);
        Assert.Equal("https://api.example.com/{{version}}/x?id={{$guid}}&a=Bearer " + VariablePreview.Mask, preview.Text);
        Assert.Equal(["version"], preview.Missing);
        Assert.DoesNotContain("s3cret", preview.Text, StringComparison.Ordinal);
        Assert.Null(VariablePreview.For("https://plain.example.com", collection, environment));
    }
}
