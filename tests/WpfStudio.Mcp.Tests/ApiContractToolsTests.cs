using System.Text.Json;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>api_contract_check as an agent meets it: what each level offers, which descriptions it reads, and how much it returns.</summary>
public sealed class ApiContractToolsTests
{
    private const string Imported = "https://api.example.test/openapi.json";

    private static IMcpToolProvider[] Providers(FakeContractHost host, FakeIde ide) => [new ApiContractToolProvider(host, ide)];

    [Fact]
    public async Task TheReadLevelOffersAReadingToolThatSendsNothing()
    {
        using var ide = new FakeIde();
        var host = new FakeContractHost();
        await using var readOnly = await McpTestServer.StartAsync(Providers(host, ide), allowControl: false, allowLaunch: true);
        var agent = await readOnly.ConnectAsync();
        var tool = Assert.Single(await agent.ListToolsAsync());
        Assert.Equal("api_contract_check", tool.Name);
        Assert.True(tool.ProtocolTool.Annotations!.ReadOnlyHint);
        Assert.False(tool.ProtocolTool.Annotations!.OpenWorldHint);
        Assert.Equal(["history", "send"], ModeChoices(tool.ProtocolTool.InputSchema));

        var report = await agent.CallAsync("api_contract_check", new { collection = "Shop" });
        Assert.Equal("check c1 description=(imported) send=False unsafe=False env=(active)", Assert.Single(host.Calls));
        Assert.Equal("history", report.Str("mode"));
        Assert.Equal(2, report.GetProperty("totals").GetProperty("requests").GetInt32());

        var error = await agent.FailAsync("api_contract_check", new { collection = "Shop", mode = "send" });
        Assert.Contains("control WpfStudio", error, StringComparison.Ordinal);
        Assert.Single(host.Calls);
    }

    [Fact]
    public async Task SendingIsOfferedAtControlAndRequestsThatChangeDataNeedStartPrograms()
    {
        using var ide = new FakeIde();
        var host = new FakeContractHost();
        await using (var control = await McpTestServer.StartAsync(Providers(host, ide)))
        {
            var agent = await control.ConnectAsync();
            var tool = Assert.Single(await agent.ListToolsAsync());
            Assert.False(tool.ProtocolTool.Annotations!.ReadOnlyHint);
            Assert.True(tool.ProtocolTool.Annotations!.DestructiveHint);
            Assert.Contains("Start programs", tool.Description, StringComparison.Ordinal);

            await agent.CallAsync("api_contract_check", new { collection = "c1", mode = "send", environment = "none" });
            Assert.Equal("check c1 description=(imported) send=True unsafe=False env=", host.Calls[^1]);
            var error = await agent.FailAsync("api_contract_check", new { collection = "Shop", mode = "send", includeUnsafe = true });
            Assert.Contains("Start programs", error, StringComparison.Ordinal);
            Assert.Single(host.Calls);
        }

        await using var launch = await McpTestServer.StartAsync(Providers(host, ide), allowLaunch: true);
        var trusted = await launch.ConnectAsync();
        await trusted.CallAsync("api_contract_check", new { collection = "Shop", mode = "send", includeUnsafe = true, environment = "Local" });
        Assert.Equal("check c1 description=(imported) send=True unsafe=True env=Local", host.Calls[^1]);
        // Mode history sends nothing, so there is nothing for includeUnsafe to allow.
        Assert.Contains("mode send only", await trusted.FailAsync("api_contract_check", new { collection = "Shop", includeUnsafe = true }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyADescriptionUnderTheSolutionOrTheImportedOneIsRead()
    {
        using var ide = new FakeIde();
        var spec = ide.Write("api/openapi.yaml", "openapi: 3.1.0\n");
        ide.Write("api/notes.txt", "not a description");
        var host = new FakeContractHost();
        await using var test = await McpTestServer.StartAsync(Providers(host, ide), allowControl: false);
        var agent = await test.ConnectAsync();

        await agent.CallAsync("api_contract_check", new { collection = "Shop", description = "api/openapi.yaml" });
        Assert.Equal($"check c1 description={spec} send=False unsafe=False env=(active)", host.Calls[^1]);
        await agent.CallAsync("api_contract_check", new { collection = "Shop", description = spec });
        Assert.Equal($"check c1 description={spec} send=False unsafe=False env=(active)", host.Calls[^1]);
        // The address the collection was imported from is the host's to read, from its own copy.
        await agent.CallAsync("api_contract_check", new { collection = "Shop", description = Imported });
        Assert.Equal("check c1 description=(imported) send=False unsafe=False env=(active)", host.Calls[^1]);
        var calls = host.Calls.Count;

        var outside = Path.Combine(Path.GetTempPath(), "openapi.json");
        Assert.Contains("outside the folder of the open solution", await agent.FailAsync("api_contract_check", new { collection = "Shop", description = outside }), StringComparison.Ordinal);
        Assert.Contains("outside the folder of the open solution", await agent.FailAsync("api_contract_check", new { collection = "Shop", description = "../openapi.json" }), StringComparison.Ordinal);
        Assert.Contains("does not fetch an address", await agent.FailAsync("api_contract_check", new { collection = "Shop", description = "https://elsewhere.example.test/openapi.json" }), StringComparison.Ordinal);
        Assert.Contains("not a .json, .yaml or .yml", await agent.FailAsync("api_contract_check", new { collection = "Shop", description = "api/notes.txt" }), StringComparison.Ordinal);
        Assert.Contains("does not exist", await agent.FailAsync("api_contract_check", new { collection = "Shop", description = "api/missing.json" }), StringComparison.Ordinal);
        // A collection made by hand has nothing to fall back on.
        Assert.Contains("was not imported from an OpenAPI description", await agent.FailAsync("api_contract_check", new { collection = "Handmade" }), StringComparison.Ordinal);
        Assert.Contains("No collection has the id or name 'Nope'", await agent.FailAsync("api_contract_check", new { collection = "Nope" }), StringComparison.Ordinal);
        Assert.Equal(calls, host.Calls.Count);

        host.Error = "The description could not be read: line 3.";
        Assert.Contains("could not be read: line 3", await agent.FailAsync("api_contract_check", new { collection = "Shop" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryListIsCappedAndSaysWhatItLeftOut()
    {
        using var ide = new FakeIde();
        var host = new FakeContractHost { Requests = 300, FindingsEach = 30, NotCalledCount = 250, LongText = new string('x', 5000) };
        await using var test = await McpTestServer.StartAsync(Providers(host, ide), allowControl: false);
        var agent = await test.ConnectAsync();

        var report = await agent.CallAsync("api_contract_check", new { collection = "Shop", maxRequests = 5, maxFindingsPerRequest = 3 });
        var totals = report.GetProperty("totals");
        Assert.Equal(300, totals.GetProperty("requests").GetInt32());
        Assert.Equal(150, totals.GetProperty("failed").GetInt32());
        Assert.Equal(150, totals.GetProperty("passed").GetInt32());
        Assert.Equal(250, totals.GetProperty("notCalled").GetInt32());
        var rows = report.Items("requests").ToList();
        Assert.Equal(5, rows.Count);
        var failed = rows.First(row => row.Str("outcome") == "failed");
        Assert.Equal(3, failed.Items("findings").Count());
        // 27 not listed here, and 4 the host had already counted past its own cap.
        Assert.Equal(31, failed.GetProperty("findingsNotListed").GetInt32());
        var actual = failed.Items("findings").First().Str("actual");
        Assert.True(actual.Length < 350, actual);
        Assert.Contains("more characters", actual, StringComparison.Ordinal);
        Assert.Equal(200, report.Items("notCalled").Count());
        Assert.Contains("shows 5 of 300 requests", report.Str("note"), StringComparison.Ordinal);
        Assert.Contains("200 of 250 operations", report.Str("note"), StringComparison.Ordinal);

        // Out of range is brought into range, not refused.
        var most = await agent.CallAsync("api_contract_check", new { collection = "Shop", maxRequests = 100_000, maxFindingsPerRequest = 0 });
        Assert.Equal(300, most.Items("requests").Count());
        Assert.Single(most.Items("requests").First(row => row.Str("outcome") == "failed").Items("findings"));

        var problems = await agent.CallAsync("api_contract_check", new { collection = "Shop", problemsOnly = true, maxRequests = 500 });
        Assert.All(problems.Items("requests"), row => Assert.Equal("failed", row.Str("outcome")));
        Assert.Equal(150, problems.Items("requests").Count());
    }

    private static string[] ModeChoices(JsonElement schema)
    {
        var mode = schema.GetProperty("properties").GetProperty("mode");
        if (!mode.TryGetProperty("enum", out var values)) values = mode.GetProperty("anyOf").EnumerateArray().First(entry => entry.TryGetProperty("enum", out _)).GetProperty("enum");
        return [.. values.EnumerateArray().Select(value => value.GetString()!)];
    }
}

/// <summary>A host with two collections, one imported, whose check returns what each test asks for and records every call.</summary>
internal sealed class FakeContractHost : IApiContractToolHost
{
    public List<string> Calls { get; } = [];
    public int Requests { get; init; } = 2;
    public int FindingsEach { get; init; } = 1;
    public int NotCalledCount { get; init; } = 1;
    public string LongText { get; init; } = "string";
    public string? Error { get; set; }

    public Task<IReadOnlyList<ApiContractToolCollection>> GetCollectionsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApiContractToolCollection>>([new("c1", "Shop", "https://api.example.test/openapi.json"), new("c2", "Handmade", null)]);

    public Task<ApiContractToolRun> CheckAsync(ApiContractToolQuery query, IProgress<StudioProgress> progress, CancellationToken cancellationToken)
    {
        if (Error is not null) throw new InvalidOperationException(Error);
        Calls.Add($"check {query.CollectionId} description={query.DescriptionPath ?? "(imported)"} send={query.Send} unsafe={query.IncludeUnsafe} env={query.Environment ?? "(active)"}");
        progress.Report(new("Checking", 1, Requests));
        var requests = Enumerable.Range(0, Requests).Select(i => i % 2 == 0
            ? new ApiContractToolRequest("r" + i, "Get pet " + i, "Pets", "GET", "{{baseUrl}}/pets/" + i, ApiContractToolOutcome.Failed, "GET /pets/{petId}", 200,
                [.. Enumerable.Range(0, FindingsEach).Select(n => new ApiContractToolFinding($"/{n}/id", "type", "integer", LongText, ApiContractToolSeverity.Error))], 4, null)
            : new ApiContractToolRequest("r" + i, "List " + i, "", "GET", "{{baseUrl}}/pets", ApiContractToolOutcome.Passed, "GET /pets", 200, [], 0, null)).ToList();
        var notCalled = Enumerable.Range(0, NotCalledCount).Select(i => new ApiContractToolOperation("POST", "/things/" + i, "addThing" + i, null, i == 0)).ToList();
        return Task.FromResult(new ApiContractToolRun("Shop", "openapi.json", "OpenAPI 3.1.0", query.Environment ?? "Local", false, requests, notCalled, NotCalledCount + 2, []));
    }
}
