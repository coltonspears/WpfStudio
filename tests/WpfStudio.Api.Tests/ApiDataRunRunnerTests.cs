using System.Text.Json;
using System.Xml.Linq;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;
using WpfStudio.Core.Net;

namespace WpfStudio.Api.Tests;

public sealed class ApiDataRunRunnerTests
{
    private static string Json(string body, int status = 200, string reason = "OK") => TestServer.Response(status, reason, body, "Content-Type: application/json");
    private static ApiDataRunFile Csv(string text) => ApiDataRunFile.Parse(text, ApiDataRunFormat.Csv, "rows.csv");
    private static string Path(ReceivedRequest request) => request.Target;

    private static ApiRequest Get(string name, string url, params ResponseTest[] tests) => new() { Name = name, Url = url, Tests = [.. tests] };

    [Fact]
    public async Task TheRowBeatsTheEnvironmentAndACaptureOfTheSamePassBeatsTheRow()
    {
        await using var server = new TestServer((request, count) => request.Target.StartsWith("/first", StringComparison.Ordinal) ? Json($$"""{"captured":"captured-{{count}}"}""") : Json("{}"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection
        {
            Name = "Order", Variables = [new("baseUrl", server.Address), new("who", "collection"), new("fallback", "collection")],
            Requests =
            [
                new ApiRequest { Name = "First", Url = "{{baseUrl}}/first?who={{who}}&id={{id}}&fallback={{fallback}}", Captures = [new ResponseCapture { Variable = "who", Expression = "$.captured" }] },
                Get("Second", "{{baseUrl}}/second?who={{who}}&id={{id}}"),
            ],
        };
        var environment = new ApiEnvironment { Name = "Dev", Variables = [new("who", "environment"), new("fallback", "environment")] };
        // The second item has no "who": that pass takes the environment's, which by then holds what the first pass captured.
        var data = ApiDataRunFile.Parse("""[{"who": "row-a", "id": "1"}, {"id": "2"}, {"who": "row-c", "id": "3"}]""", ApiDataRunFormat.Json);

        var report = await new CollectionRunner(sender).RunAsync(collection, null, environment, new RunOptions { Data = data, Iterations = 50 }, null, CancellationToken.None);

        Assert.True(report.Succeeded, report.Summary);
        Assert.Equal(
            [
                "/first?who=row-a&id=1&fallback=environment", "/second?who=captured-1&id=1",
                "/first?who=captured-1&id=2&fallback=environment", "/second?who=captured-3&id=2",
                "/first?who=row-c&id=3&fallback=environment", "/second?who=captured-5&id=3",
            ],
            server.Requests.Select(Path));
        Assert.Equal((3, 6), (report.Iterations, report.Planned));
        Assert.Equal([0, 0, 1, 1, 2, 2], report.Results.Select(result => result.DataRowIndex ?? -1));
        Assert.Same(data, report.Data);
        // What the run captured is stored as after any run; the row's values are not.
        Assert.Equal("captured-5", Assert.Single(report.CapturedVariables).Value);
        Assert.DoesNotContain(environment.Variables, variable => variable.Key == "id");

        // Without an environment, captures go into the collection's variables, under the row's values.
        var bare = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Data = Csv("who,id\nrow-x,9\n") }, null, CancellationToken.None);
        Assert.True(bare.Succeeded, bare.Summary);
        Assert.Equal(["/first?who=row-x&id=9&fallback=collection", "/second?who=captured-7&id=9"], server.Requests.Skip(6).Select(Path));
    }

    [Fact]
    public async Task TheExpectedStatusColumnChecksTheRequestsThatUseTheRow()
    {
        await using var server = new TestServer((request, _) => request.Target switch
        {
            "/users/2" => Json("{}", 404, "Not Found"),
            "/users/3" => Json("{}", 201, "Created"),
            _ => Json("{}"),
        });
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection
        {
            Name = "Users", Variables = [new("baseUrl", server.Address)],
            Requests = [Get("Get user", "{{baseUrl}}/users/{{id}}"), Get("Health", "{{baseUrl}}/health")],
        };
        var data = Csv("id,ExpectedStatus\n1,200\n2,200\n3,2xx\n4,\n");

        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Data = data }, null, CancellationToken.None);

        var users = report.Results.Where(result => result.Name == "Get user").ToArray();
        Assert.Equal(["Status equals 200 (data file's ExpectedStatus column)"], users[0].Tests.Select(test => test.Description));
        Assert.True(users[0].Tests[0].Passed);
        var failed = Assert.Single(users[1].Tests);
        Assert.False(failed.Passed);
        Assert.Equal("404", failed.Actual);
        Assert.Equal(RunOutcome.Failed, users[1].Outcome);
        Assert.Equal("Status is one of 2xx (data file's ExpectedStatus column)", Assert.Single(users[2].Tests).Description);
        Assert.True(users[2].Tests[0].Passed);
        // A row that leaves the column empty is not checked, and nor is a request that uses none of the row's values.
        Assert.Empty(users[3].Tests);
        Assert.All(report.Results.Where(result => result.Name == "Health"), result => Assert.Empty(result.Tests));
        Assert.Equal([1], ApiDataRunRows.Failed(report));

        // When no request uses the row's values, every request is checked.
        collection.Requests = [Get("Missing user", "{{baseUrl}}/users/2"), Get("Health", "{{baseUrl}}/health")];
        var only = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Data = Csv("expectedStatus\n200\n") }, null, CancellationToken.None);
        Assert.Equal([1, 1], only.Results.Select(result => result.Tests.Count));
        Assert.Equal([false, true], only.Results.Select(result => result.Tests[0].Passed));
    }

    [Fact]
    public async Task ARunTakesARangeOfRowsOrOnlyThoseThatFailedLastTime()
    {
        Assert.Equal([2, 3, 4], ApiDataRunRows.Select(10, 3, 5));
        Assert.Equal(Enumerable.Range(0, 10), ApiDataRunRows.Select(10, 0, 99));
        Assert.Empty(ApiDataRunRows.Select(10, 6, 2));
        Assert.Empty(ApiDataRunRows.Select(0, 1, 1));
        Assert.Equal([1, 7], ApiDataRunRows.Select(10, 1, 10, [1, 7, 12]));
        Assert.Equal([7], ApiDataRunRows.Select(10, 3, 10, [1, 7, 12]));

        await using var server = new TestServer((request, _) => request.Target.EndsWith("/bad", StringComparison.Ordinal) ? Json("{}", 500, "Server Error") : Json("{}"));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection { Name = "Rows", Variables = [new("baseUrl", server.Address)], Requests = [Get("Item", "{{baseUrl}}/items/{{item}}", new ResponseTest { Operator = TestOperator.IsSuccess })] };
        var data = Csv("item\na\nbad\nc\n");
        var runner = new CollectionRunner(sender);

        var range = await runner.RunAsync(collection, null, null, new RunOptions { Data = data, DataRows = ApiDataRunRows.Select(data.Rows.Count, 2, 3) }, null, CancellationToken.None);
        Assert.Equal([1, 2], range.Results.Select(result => result.DataRowIndex ?? -1));
        Assert.Equal(["/items/bad", "/items/c"], server.Requests.Select(Path));
        Assert.Equal([1], ApiDataRunRows.Failed(range));

        var again = await runner.RunAsync(collection, null, null, new RunOptions { Data = data, DataRows = ApiDataRunRows.Select(data.Rows.Count, 1, data.Rows.Count, ApiDataRunRows.Failed(range)) }, null, CancellationToken.None);
        Assert.Equal([1], again.Results.Select(result => result.DataRowIndex ?? -1));
        Assert.Equal("/items/bad", server.Requests.Last().Target);

        var none = await runner.RunAsync(collection, null, null, new RunOptions { Data = data, DataRows = [] }, null, CancellationToken.None);
        Assert.Equal((0, 0), (none.Planned, none.Results.Count));
    }

    [Fact]
    public async Task ExportsWriteEachRowsValuesAndHideSecretLookingColumns()
    {
        var (password, key) = (TestSecrets.Make("password"), TestSecrets.Make("key"));
        await using var server = new TestServer((request, _) => Json(request.Body));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection
        {
            Name = "Accounts", Variables = [new("baseUrl", server.Address)],
            Requests =
            [
                new ApiRequest
                {
                    Name = "Log in", Method = "POST", Url = "{{baseUrl}}/login", BodyMode = BodyMode.Json, Body = """{"email":"{{email}}","password":"{{password}}"}""",
                    Headers = [new KeyValue("X-Api-Key", "{{apiKey}}")],
                    Tests = [new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Contains, Expected = "{{password}}" }, new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Equals, Expected = "{{apiKey}}" }],
                },
            ],
        };
        var data = Csv($"email,password,apiKey,=sum\nann@example.com,{password},{key},=1+1\n");

        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Data = data }, null, CancellationToken.None);

        // The real values were sent; the failing test's words name the variable instead of showing it.
        var sent = Assert.Single(server.Requests);
        Assert.Contains(password, sent.Body, StringComparison.Ordinal);
        Assert.Equal(key, sent.Header("X-Api-Key"));
        Assert.Equal(["Body contains {{password}}", "Body equals {{apiKey}}"], report.Results[0].Tests.Select(test => test.Description));
        Assert.Equal([true, false], report.Results[0].Tests.Select(test => test.Passed));

        var json = RunReportExporter.ToJson(report);
        var junit = RunReportExporter.ToJUnitXml(report);
        var csv = RunReportExporter.ToCsv(report);
        foreach (var text in new[] { json, junit, csv })
        {
            Assert.DoesNotContain(password, text, StringComparison.Ordinal);
            Assert.DoesNotContain(key, text, StringComparison.Ordinal);
            Assert.Contains("ann@example.com", text, StringComparison.Ordinal);
            Assert.Contains(ApiDataRunFile.HiddenValue, text, StringComparison.Ordinal);
        }
        using var document = JsonDocument.Parse(json);
        Assert.Equal("rows.csv", document.RootElement.GetProperty("dataFile").GetString());
        var result = document.RootElement.GetProperty("results")[0];
        Assert.Equal(1, result.GetProperty("row").GetInt32());
        Assert.Equal(ApiDataRunFile.HiddenValue, result.GetProperty("data").GetProperty("password").GetString());
        Assert.Equal("=1+1", result.GetProperty("data").GetProperty("=sum").GetString());

        var suite = XDocument.Parse(junit).Root!.Element("testsuite")!;
        Assert.Equal("Log in (row 1)", suite.Attribute("name")!.Value);
        var properties = suite.Element("properties")!.Elements("property").ToDictionary(property => property.Attribute("name")!.Value, property => property.Attribute("value")!.Value);
        Assert.Equal(("1", "ann@example.com", ApiDataRunFile.HiddenValue), (properties["row"], properties["data.email"], properties["data.apiKey"]));

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Row,email,password,apiKey,'=sum,Folder,Request,", lines[0], StringComparison.Ordinal);
        // A value that starts like a formula is written as text.
        Assert.StartsWith("1,ann@example.com,(hidden),(hidden),'=1+1,,Log in,POST,{{baseUrl}}/login,Failed,200,", lines[1], StringComparison.Ordinal);
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public async Task AFullRunOfThreeRowsWithOneFailingReportsEachRow()
    {
        await using var server = new TestServer((request, _) => request.Target switch
        {
            "/signup" when request.Body.Contains("\"name\":\"\"", StringComparison.Ordinal) => Json("""{"error":"name"}""", 400, "Bad Request"),
            "/signup" => Json("""{"id":7}""", 201, "Created"),
            _ => Json("{}"),
        });
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection
        {
            Name = "Sign-ups", Variables = [new("baseUrl", server.Address)],
            Requests =
            [
                new ApiRequest { Name = "Sign up", Method = "POST", Url = "{{baseUrl}}/signup", BodyMode = BodyMode.Json, Body = """{"name":"{{name}}","plan":"{{plan}}"}""" },
                Get("Ping", "{{baseUrl}}/ping", new ResponseTest { Subject = TestSubject.Status, Expected = "200" }),
            ],
        };
        var data = ApiDataRunFile.Parse("""
            [
              {"name": "Ann", "plan": "free", "expectedStatus": 201},
              {"name": "", "plan": "pro", "expectedStatus": 201},
              {"name": "Cy", "plan": "free", "expectedStatus": 201}
            ]
            """, ApiDataRunFormat.Json, "signups.json");
        var progress = new List<RunProgress>();

        var report = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Data = data, StopOnFailure = false }, new SynchronousProgress<RunProgress>(progress.Add), CancellationToken.None);

        Assert.Equal(6, report.Results.Count);
        Assert.Equal(12, progress.Count);
        Assert.Equal([1, 2, 3], report.Results.GroupBy(result => result.DataRowIndex).Select(group => group.Key!.Value + 1));
        Assert.Equal([RunOutcome.Passed, RunOutcome.Failed, RunOutcome.Passed], report.Results.Where(result => result.Name == "Sign up").Select(result => result.Outcome));
        Assert.Equal((1, 5), (report.Failed, report.Passed));
        Assert.Equal([1], ApiDataRunRows.Failed(report));
        Assert.StartsWith("6 requests: 5 passed, 1 failed · 5 of 6 tests passed", report.Summary, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(RunReportExporter.ToJson(report));
        var results = document.RootElement.GetProperty("results").EnumerateArray().ToArray();
        Assert.Equal([1, 1, 2, 2, 3, 3], results.Select(result => result.GetProperty("row").GetInt32()));
        Assert.Equal(["Ann", "Ann", "", "", "Cy", "Cy"], results.Select(result => result.GetProperty("data").GetProperty("name").GetString()));
        Assert.Equal(["name", "plan", "expectedStatus"], document.RootElement.GetProperty("dataColumns").EnumerateArray().Select(column => column.GetString()));

        // Stopping at the first failure stops within the row that failed.
        var stopped = await new CollectionRunner(sender).RunAsync(collection, null, null, new RunOptions { Data = data, StopOnFailure = true }, null, CancellationToken.None);
        Assert.Equal([0, 0, 1], stopped.Results.Select(result => result.DataRowIndex ?? -1));
        Assert.True(stopped.StoppedOnFailure);
        Assert.Equal(3, stopped.NotRun);
    }

    [Fact]
    public void UsageNamesTheColumnsTheRequestsUseAndTheVariablesNothingDefines()
    {
        var collection = new ApiCollection
        {
            Name = "Usage", Variables = [new("baseUrl", "https://{{host}}"), new("host", "api.example.com")],
            Auth = new ApiAuth { Kind = AuthKind.Bearer, Token = "{{token}}" },
            Requests =
            [
                new ApiRequest { Name = "Sign in", Method = "POST", Url = "{{baseUrl}}/sign-in", Body = """{"user":"{{user}}"}""", BodyMode = BodyMode.Json, Auth = new ApiAuth { Kind = AuthKind.None }, Captures = [new ResponseCapture { Variable = "token", Expression = "$.token" }] },
                new ApiRequest { Name = "Find", Url = "{{baseUrl}}/items/{{ id }}?q={{query}}&r={{region}}&n={{$guid}}", Headers = [new KeyValue("X-Greeting", "{{greeting}}")] },
            ],
        };
        var environment = new ApiEnvironment { Variables = [new("query", "all"), new("greeting", "Hello {{name}}")] };

        var usage = ApiDataRunUsage.Analyze(collection, null, environment, ["id", "user", "name", "spare"]);

        Assert.Equal(["id", "user", "name"], usage.UsedColumns);
        Assert.Equal(["spare"], usage.UnusedColumns);
        // The token is captured by the request before; the others are defined somewhere or generated.
        Assert.Equal(["region"], usage.Missing);
        Assert.True(usage.IsUsed("token"));
        Assert.Contains("host", ApiDataRunUsage.NamesUsedBy(collection.Requests[1], collection, environment));
    }

    [Fact]
    public async Task TheRunnerRemembersEachCollectionsDataFileAndFailedRowsPerSolution()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WpfStudio-ApiDataRunSettings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = ApiDataRunSettings.PathFor(root, System.IO.Path.Combine(root, "My App", "My App.sln"));
            Assert.NotEqual(path, ApiDataRunSettings.PathFor(root, System.IO.Path.Combine(root, "Other", "Other.sln")));
            var data = System.IO.Path.Combine(root, "rows.csv");
            Directory.CreateDirectory(root);
            await File.WriteAllTextAsync(data, "id\n1\n2\n");
            var info = new FileInfo(data);
            var settings = new ApiDataRunSettings(path);
            Assert.Null(await settings.LoadAsync("c1"));

            await settings.SaveAsync("c1", new ApiDataRunMemory { DataFile = data, FailedRows = [1], Length = info.Length, WrittenUtc = info.LastWriteTimeUtc });
            await settings.SaveAsync("c2", new ApiDataRunMemory { DataFile = "elsewhere.json" });
            var remembered = await new ApiDataRunSettings(path).LoadAsync("c1");
            Assert.Equal(data, remembered!.DataFile);
            Assert.Equal([1], remembered.FailedRowsIn(new FileInfo(data)));

            // Rows that failed in another version of the file mean nothing in this one.
            await File.AppendAllTextAsync(data, "3\n");
            Assert.Empty(remembered.FailedRowsIn(new FileInfo(data)));

            await settings.SaveAsync("c1", null);
            Assert.Null(await settings.LoadAsync("c1"));
            Assert.Equal("elsewhere.json", (await settings.LoadAsync("c2"))!.DataFile);

            // A damaged file is read as empty and replaced at the next save.
            await File.WriteAllTextAsync(path, "{ not json");
            Assert.Null(await settings.LoadAsync("c2"));
            await settings.SaveAsync("c3", new ApiDataRunMemory { DataFile = data });
            Assert.Equal(data, (await settings.LoadAsync("c3"))!.DataFile);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Reports progress on the calling thread, so a test sees every report before the run returns.</summary>
    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
