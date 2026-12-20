using System.Text.Json;
using WpfStudio.Api.Contract;
using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Core.Net;
using static WpfStudio.Api.Tests.ApiContractSamples;

namespace WpfStudio.Api.Tests;

/// <summary>Whole checks: from the history and by sending, what is sent and what is not, what reports hold, and finding descriptions.</summary>
public sealed class ApiContractRunnerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wpfstudio-api-contract-run-" + Guid.NewGuid().ToString("N"));

    public ApiContractRunnerTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    private const string Rex = """{"id":1,"name":"Rex","kind":"dog"}""";

    private static string Json(string body, int status = 200, params string[] headers) =>
        TestServer.Response(status, status switch { 200 => "OK", 204 => "No Content", _ => "Other" }, body, ["Content-Type: application/json", .. headers]);

    /// <summary>A pet shop that answers as its description says, except for pet 2, whose id comes back as text.</summary>
    private static TestServer PetShop() => new((request, _) => (request.Method, request.Target) switch
    {
        ("GET", "/v1/pets") => Json($"[{Rex}]", 200, "X-Total-Count: 1"),
        ("GET", "/v1/pets/1") => Json(Rex),
        ("GET", "/v1/pets/2") => Json("""{"id":"two","name":"Tom","kind":"cat"}"""),
        ("DELETE", "/v1/pets/1") => TestServer.Response(204, "No Content", ""),
        _ => Json("""{"title":"Not here"}""", 404),
    });

    private static ApiRequest Request(string name, string method, string url) => new() { Name = name, Method = method, Url = url };

    private static ApiCollection Shop(string address) => new()
    {
        Name = "Shop",
        Variables = [new("baseUrl", address + "/v1")],
        Folders = [new ApiFolder { Name = "Pets", Requests = [Request("Get Rex", "GET", "{{baseUrl}}/pets/1"), Request("Get Tom", "GET", "{{baseUrl}}/pets/2")] }],
        Requests =
        [
            Request("List", "GET", "{{baseUrl}}/pets"),
            Request("Remove Rex", "DELETE", "{{baseUrl}}/pets/1"),
            Request("Owners", "GET", "{{baseUrl}}/owners"),
        ],
    };

    private static ApiContractRequestResult Result(ApiContractReport report, string name) => report.Results.Single(result => result.Name == name);

    [Fact]
    public async Task SendingChecksEachSafeRequestAndLeavesTheOthersUnsentUnlessAskedFor()
    {
        await using var server = PetShop();
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = Shop(server.Address);
        var progress = new List<ApiContractProgress>();
        var report = await new ApiContractRunner(sender, null).CheckAsync(PetShopDocument(), collection, null, new ApiContractRunOptions { Mode = ApiContractSourceMode.Send },
            new ListProgress(progress), CancellationToken.None);

        // Folders first, as the sidebar and the collection runner order them.
        Assert.Equal(["Get Rex", "Get Tom", "List", "Remove Rex", "Owners"], report.Results.Select(result => result.Name));
        Assert.Equal(ApiContractOutcome.Passed, Result(report, "Get Rex").Outcome);
        Assert.Equal("Pets", Result(report, "Get Rex").Folder);
        Assert.Equal(ApiContractOutcome.Passed, Result(report, "List").Outcome);
        Assert.Equal(200, Result(report, "List").StatusCode);

        var tom = Result(report, "Get Tom");
        Assert.Equal(ApiContractOutcome.Failed, tom.Outcome);
        Assert.Equal("getPet", tom.Operation!.OperationId);
        var finding = Assert.Single(tom.Findings);
        Assert.Equal(("/id", "type", "integer", "string"), (finding.Path, finding.Rule, finding.Expected, finding.Actual));

        var remove = Result(report, "Remove Rex");
        Assert.Equal(ApiContractOutcome.NotChecked, remove.Outcome);
        Assert.Contains("change data", remove.NotChecked, StringComparison.Ordinal);
        var owners = Result(report, "Owners");
        Assert.Equal(ApiContractOutcome.Failed, owners.Outcome);
        Assert.Equal("operation", Assert.Single(owners.Findings).Rule);
        Assert.Contains("GET /owners", owners.Findings[0].Actual, StringComparison.Ordinal);

        // Only the three safe requests that call an operation went out.
        Assert.Equal(["GET /v1/pets", "GET /v1/pets/1", "GET /v1/pets/2"], server.Requests.Select(request => request.Method + " " + request.Target).Order(StringComparer.Ordinal));
        Assert.Equal(["addPet", "inventory", "myPets", "petPhoto"], report.NotCalled.Select(operation => operation.OperationId!).Order(StringComparer.Ordinal));
        Assert.Equal((2, 0, 2, 1), (report.Passed, report.WithWarnings, report.Failed, report.NotChecked));
        Assert.Equal(new ApiContractProgress(5, 5, null), progress[^1]);
        Assert.Contains(progress, step => step.Current == "Get Tom");

        var unsafeReport = await new ApiContractRunner(sender, null).CheckAsync(PetShopDocument(), collection, null,
            new ApiContractRunOptions { Mode = ApiContractSourceMode.Send, IncludeUnsafe = true }, null, CancellationToken.None);
        Assert.Equal(ApiContractOutcome.Passed, Result(unsafeReport, "Remove Rex").Outcome);
        Assert.Equal(204, Result(unsafeReport, "Remove Rex").StatusCode);
        Assert.Contains(server.Requests, request => request.Method == "DELETE");
    }

    [Fact]
    public async Task TheHistoryIsReadAsStoredAndNothingIsSent()
    {
        var store = new ResponseHistoryStore(_folder, null);
        var collection = Shop("http://127.0.0.1:9");
        var rex = collection.Folders[0].Requests[0];
        var tom = collection.Folders[0].Requests[1];
        var list = collection.Requests[0];
        var now = DateTimeOffset.Now;
        // An older broken response, then a newer one that fits: the newest is checked, even when it is an example.
        await store.SaveAsync(new ResponseHistoryFile
        {
            RequestId = rex.Id,
            Entries =
            [
                new ResponseRecord { StatusCode = 200, MediaType = "application/json", Body = """{"id":"one"}""", ReceivedAt = now.AddMinutes(-5) },
                new ResponseRecord { StatusCode = 200, MediaType = "application/json", Body = Rex, ReceivedAt = now, IsExample = true },
            ],
        });
        await store.SaveAsync(new ResponseHistoryFile
        {
            RequestId = list.Id,
            Entries = [new ResponseRecord { StatusCode = 200, MediaType = "application/json", Body = $"[{Rex}]", ReceivedAt = now }],
        });
        // An unreadable history is left as it is: the store's own load would set it aside.
        var broken = Path.Combine(store.Directory, tom.Id + ".json");
        await File.WriteAllTextAsync(broken, "{ not json");

        var report = await new ApiContractRunner(null, ApiContractRunner.FromHistory(store)).CheckAsync(PetShopDocument(), collection, null, new ApiContractRunOptions(), null, CancellationToken.None);

        Assert.Equal(ApiContractOutcome.Passed, Result(report, "Get Rex").Outcome);
        Assert.Equal(now, Result(report, "Get Rex").ReceivedAt);
        // The stored list response has no X-Total-Count.
        Assert.Equal("header", Assert.Single(Result(report, "List").Findings).Rule);
        Assert.Contains("No response in its history", Result(report, "Get Tom").NotChecked, StringComparison.Ordinal);
        // History mode reads what was sent before, whatever the method.
        Assert.Contains("No response in its history", Result(report, "Remove Rex").NotChecked, StringComparison.Ordinal);
        Assert.True(File.Exists(broken));
        Assert.Equal(3, Directory.GetFiles(store.Directory).Length);
    }

    [Fact]
    public async Task WhatAReportHoldsHasTheRequestsCredentialsTakenOut()
    {
        var key = TestSecrets.Make("key");
        await using var server = new TestServer((request, _) => Json($$"""{"id":1,"name":"Rex","kind":"{{key}}"}"""));
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = new ApiCollection { Name = "Shop", Requests = [Request("Get Rex", "GET", "{{baseUrl}}/pets/1?key=" + key)] };
        var environment = new ApiEnvironment { Name = "Local", Variables = [new("baseUrl", server.Address + "/v1"), new("apiKey", key) { Secret = true }] };

        var report = await new ApiContractRunner(sender, null).CheckAsync(PetShopDocument(), collection, environment, new ApiContractRunOptions { Mode = ApiContractSourceMode.Send }, null, CancellationToken.None);

        var result = Assert.Single(report.Results);
        var finding = Assert.Single(result.Findings);
        Assert.Equal("enum", finding.Rule);
        Assert.Equal("\"{{apiKey}}\"", finding.Actual);
        Assert.DoesNotContain(key, result.Url, StringComparison.Ordinal);
        Assert.DoesNotContain(key, ApiContractExport.ToJson(report), StringComparison.Ordinal);
        Assert.DoesNotContain(key, ApiContractExport.ToMarkdown(report), StringComparison.Ordinal);
        Assert.Equal("Local", report.Environment);
    }

    [Fact]
    public async Task ACancelledCheckSaysSoAndALargeCollectionIsCheckedUpToTheCap()
    {
        var collection = Shop("http://127.0.0.1:9");
        var history = ApiContractRunner.FromHistory(new ResponseHistoryStore(_folder, null));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var report = await new ApiContractRunner(null, history).CheckAsync(PetShopDocument(), collection, null, new ApiContractRunOptions(), null, cancelled.Token);
        Assert.True(report.Cancelled);
        Assert.Empty(report.Results);
        Assert.EndsWith("cancelled", report.Summary, StringComparison.Ordinal);

        var capped = await new ApiContractRunner(null, history).CheckAsync(PetShopDocument(), collection, null, new ApiContractRunOptions { MaxRequests = 2 }, null, CancellationToken.None);
        Assert.Equal(2, capped.Results.Count);
        Assert.Contains(capped.Problems, problem => problem.Contains("first 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheExportsHoldTheResultsFindingsAndOperationsNotCalled()
    {
        await using var server = PetShop();
        using var sender = new ApiSender(() => ProxyConfiguration.Direct);
        var collection = Shop(server.Address);
        collection.Folders[0].Requests[1].Name = "Get | Tom";
        var report = await new ApiContractRunner(sender, null).CheckAsync(PetShopDocument(), collection, null, new ApiContractRunOptions { Mode = ApiContractSourceMode.Send }, null, CancellationToken.None);

        using var json = JsonDocument.Parse(ApiContractExport.ToJson(report));
        var root = json.RootElement;
        Assert.Equal(ApiContractExport.JsonFormat, root.GetProperty("format").GetString());
        Assert.Equal("send", root.GetProperty("mode").GetString());
        Assert.Equal(5, root.GetProperty("totals").GetProperty("requests").GetInt32());
        Assert.Equal(2, root.GetProperty("totals").GetProperty("failed").GetInt32());
        Assert.Equal(4, root.GetProperty("notCalled").GetArrayLength());
        var tom = root.GetProperty("results").EnumerateArray().Single(result => result.GetProperty("name").GetString() == "Get | Tom");
        Assert.Equal("failed", tom.GetProperty("outcome").GetString());
        Assert.Equal("/id", tom.GetProperty("findings")[0].GetProperty("path").GetString());
        Assert.Equal("getPet", tom.GetProperty("operation").GetProperty("operationId").GetString());

        var markdown = ApiContractExport.ToMarkdown(report);
        Assert.Contains("# Shop against petshop.yaml", markdown, StringComparison.Ordinal);
        Assert.Contains("| Pets / Get \\| Tom | GET /pets/{petId} | 200 | Failed | 1 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| /id | type | integer | string | error |", markdown, StringComparison.Ordinal);
        Assert.Contains("## Not called", markdown, StringComparison.Ordinal);
        Assert.Contains("- `POST /pets`: Add a pet", markdown, StringComparison.Ordinal);
        Assert.Contains("- `GET /pets/{petId}/photo` (deprecated)", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void DescriptionsAreFoundInAFolderOutsideBuildOutput()
    {
        void Write(string relative, string text)
        {
            var path = Path.Combine(_folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        Write("Shop.Api/openapi.yaml", "# The shop\nopenapi: 3.0.3\ninfo:\n  title: Shop\n");
        Write("docs/pets.json", """{ "openapi" : "3.1.0", "info": {} }""");
        Write("docs/notes.yml", "title: not a description\n");
        Write("Shop.Api/bin/Debug/openapi.yaml", "openapi: 3.0.3\n");
        Write("node_modules/x/openapi.json", """{"openapi":"3.0.0"}""");
        Write("legacy/swagger.json", """{"swagger":"2.0"}""");
        Write("package.json", """{"name":"shop"}""");

        var found = ApiContractDiscovery.Find(_folder).Select(path => Path.GetRelativePath(_folder, path).Replace('\\', '/')).ToList();
        // Breadth first, folders in name order: docs before Shop.Api.
        Assert.Equal(["docs/pets.json", "Shop.Api/openapi.yaml"], found);
        Assert.Empty(ApiContractDiscovery.Find(Path.Combine(_folder, "missing")));
    }

    private sealed class ListProgress(List<ApiContractProgress> steps) : IProgress<ApiContractProgress>
    {
        public void Report(ApiContractProgress value) => steps.Add(value);
    }
}
