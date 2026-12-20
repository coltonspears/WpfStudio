using System.Text.Json;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The tools for quick actions, coverage, search, tasks, packages, Git and the API client as an agent meets them: a real server
/// over HTTP and hosts that answer with what each test put in.
/// </summary>
public sealed class McpWorkspaceToolsTests
{
    private static readonly string[] ReadTools = ["code_actions", "coverage_summary", "coverage_file", "search_text", "tasks_list", "tasks_status", "packages_list", "git_status", "git_diff", "git_log", "api_requests_list"];

    [Fact]
    public async Task EachToolIsOfferedAtItsAccessLevel()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide);
        await using (var readOnly = await McpTestServer.StartAsync(hosts.Providers(), allowControl: false, allowBuild: true, allowLaunch: true))
        {
            var tools = await (await readOnly.ConnectAsync()).ListToolsAsync();
            Assert.Superset(ReadTools.ToHashSet(), tools.Select(t => t.Name).ToHashSet());
            Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations!.ReadOnlyHint, t.Name));
            Assert.DoesNotContain(tools, t => t.Name is "code_apply_action" or "coverage_run" or "tasks_run" or "tasks_cancel" or "api_send");
        }
        await using (var control = await McpTestServer.StartAsync(hosts.Providers()))
        {
            var names = (await (await control.ConnectAsync()).ListToolsAsync()).Select(t => t.Name).ToHashSet();
            Assert.Superset(new HashSet<string> { "code_apply_action", "tasks_cancel", "api_send" }, names);
            Assert.DoesNotContain("coverage_run", names);
            Assert.DoesNotContain("tasks_run", names);
        }
        await using var everything = await McpTestServer.StartAsync(hosts.Providers(), allowBuild: true, allowLaunch: true);
        var all = await (await everything.ConnectAsync()).ListToolsAsync();
        Assert.Contains(all, t => t.Name == "coverage_run");
        Assert.Contains(all, t => t.Name == "tasks_run");
        // Every tool says what it takes and what it gives.
        Assert.All(all.Where(t => ReadTools.Contains(t.Name) || t.Name is "code_apply_action" or "coverage_run" or "tasks_run" or "tasks_cancel" or "api_send"), t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description), t.Name);
            Assert.Equal(JsonValueKind.Object, t.ProtocolTool.InputSchema.ValueKind);
            Assert.NotNull(t.ProtocolTool.OutputSchema);
        });
        // api_send is listed at Control so that reads can be sent; its description says what else other methods need.
        var send = all.Single(t => t.Name == "api_send");
        Assert.True(send.ProtocolTool.Annotations!.DestructiveHint);
        Assert.Contains("Start programs", send.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuickActionsAreListedWithIdsForTheirVersionAndAppliedThroughTheReview()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide)
        {
            Actions = new(7, [new("a1", "Add 'using System.Linq'", "Fix"), new("a2", "Extract method", "Refactor"), .. Enumerable.Range(0, 120).Select(i => new StudioCodeAction("x" + i, "More " + i, "Refactor"))]),
            Applied = new("Add 'using System.Linq'", true, [new(ide.Cart, 1, false, false, null)], ["The change touches a generated file."]),
        };
        await using var test = await McpTestServer.StartAsync(hosts.Providers());
        var agent = await test.ConnectAsync();

        var listed = await agent.CallAsync("code_actions", new { path = "src/Shop/Cart.cs", line = 4, column = 16, endLine = 4, endColumn = 30 });
        Assert.Equal($"actions {ide.Cart} 4:16-4:30", hosts.Calls[0]);
        var rows = listed.Items("actions").ToArray();
        Assert.Equal(100, rows.Length);
        Assert.Equal(["7.a1", "7.a2"], rows.Take(2).Select(r => r.Str("id")));
        Assert.Equal(["fix", "refactor"], rows.Take(2).Select(r => r.Str("kind")));
        Assert.True(listed.GetProperty("truncated").GetBoolean());

        var applied = await agent.CallAsync("code_apply_action", new { path = ide.Cart, id = "7.a1" });
        Assert.Equal($"apply {ide.Cart} 7 a1 save=False", hosts.Calls[^1]);
        Assert.True(applied.GetProperty("applied").GetBoolean());
        Assert.Equal("Add 'using System.Linq'", applied.Str("title"));
        Assert.Contains("left unsaved", applied.Str("note"));
        Assert.Single(applied.Items("warnings"));

        Assert.Contains("not an id code_actions gave", await agent.FailAsync("code_apply_action", new { path = ide.Cart, id = "a1" }));
        Assert.Contains("not one", await agent.FailAsync("code_actions", new { path = ide.View, line = 1, column = 1 }));
        Assert.Contains("both endLine and endColumn", await agent.FailAsync("code_actions", new { path = ide.Cart, line = 1, column = 1, endLine = 2 }));
        Assert.Contains("ends before it starts", await agent.FailAsync("code_actions", new { path = ide.Cart, line = 3, column = 1, endLine = 2, endColumn = 1 }));
        Assert.Contains("outside the folder", await agent.FailAsync("code_actions", new { path = Path.Combine(Path.GetTempPath(), "Elsewhere.cs"), line = 1, column = 1 }));
        // A stale version is the host's to refuse, and its sentence reaches the model.
        hosts.ApplyError = "The file changed since code_actions listed this action. Call code_actions again.";
        Assert.Contains("changed since", await agent.FailAsync("code_apply_action", new { path = ide.Cart, id = "6.a1" }));

        hosts.Actions = new(8, [], "The language service is still loading the solution.");
        Assert.Contains("still loading", (await agent.CallAsync("code_actions", new { path = ide.Cart, line = 1, column = 1 })).Str("note"));
    }

    [Fact]
    public void ActionIdsCarryTheVersionTheyBelongTo()
    {
        Assert.Equal((12L, "abc.def"), CodeActionTools.Decode(CodeActionTools.Encode(12, "abc.def")));
        foreach (string bad in new[] { "", ".abc", "12.", "x.abc", "-1.abc" })
            Assert.Throws<ModelContextProtocol.McpException>(() => CodeActionTools.Decode(bad));
    }

    [Fact]
    public async Task CoverageIsSummarizedLeastCoveredFirstAndAFileGivesItsUncoveredRanges()
    {
        using var ide = new FakeIde();
        string order = ide.Write("src/Shop/Order.cs", "class Order {}");
        var hosts = new FakeWorkspaceHosts(ide);
        await using var test = await McpTestServer.StartAsync(hosts.Providers(), allowBuild: true);
        var agent = await test.ConnectAsync();

        Assert.Contains("coverage_run", await agent.FailAsync("coverage_summary"));

        hosts.Coverage = new(DateTimeOffset.Now, "coverlet", [
            new(ide.Cart, "Shop", true, [new(3, 2), new(4, 0), new(6, 0), new(8, 1, 1, 2), new(9, 1), new(10, 0)]),
            new(order, "Shop", true, [new(1, 1), new(2, 1)]),
            new("/build/agent/Other.cs", "Other", false, [new(1, 0)]),
        ], ["Shop.Tests ran without a collector."]);
        var summary = await agent.CallAsync("coverage_summary");
        Assert.Equal(5, summary.GetProperty("total").GetProperty("covered").GetInt32());
        Assert.Equal(8, summary.GetProperty("total").GetProperty("coverable").GetInt32());
        Assert.Equal(62.5, summary.GetProperty("total").Num("percent"));
        Assert.Equal(["Shop"], summary.Items("projects").Select(p => p.Str("project")));
        Assert.Equal([ide.Cart, order], summary.Items("files").Select(f => f.Str("path")));
        Assert.Single(summary.Items("notes"));
        var paged = await agent.CallAsync("coverage_summary", new { limit = 1 });
        Assert.Equal(1, paged.GetProperty("nextOffset").GetInt32());
        Assert.Contains("Its projects are: Shop.", await agent.FailAsync("coverage_summary", new { project = "Nope" }));

        var file = await agent.CallAsync("coverage_file", new { path = "src/Shop/Cart.cs" });
        // Lines 4 and 6 are one range: line 5 was not measured, so it holds no code to split it.
        Assert.Equal(["4-6", "10"], file.Items("uncovered").Select(r => r.GetString()));
        Assert.Equal(["8"], file.Items("partial").Select(r => r.GetString()));
        Assert.False(file.GetProperty("edited").GetBoolean());
        hosts.Edited = true;
        Assert.Contains("changed since this run", (await agent.CallAsync("coverage_file", new { path = ide.Cart })).Str("note"));
        Assert.Contains("did not measure", await agent.FailAsync("coverage_file", new { path = ide.Notes }));

        var run = await agent.CallAsync("coverage_run", new { tests = new[] { "Shop.Tests", "OrderTests", "CartTests.Removes" } });
        Assert.True(run.GetProperty("collected").GetBoolean());
        Assert.Equal(5, run.GetProperty("total").GetProperty("covered").GetInt32());
        Assert.Equal($"coverage {ide.TestsProject}||; {ide.TestsProject}|Shop.Tests.OrderTests|; {ide.TestsProject}|Shop.Tests.CartTests|Removes save=False", hosts.Calls[^1]);
        await agent.CallAsync("coverage_run");
        Assert.Equal("coverage || save=False", hosts.Calls[^1]);
        Assert.Contains("No test project, class or test", await agent.FailAsync("coverage_run", new { tests = new[] { "Nope" } }));
    }

    [Fact]
    public void CoverageRangesAreBrokenOnlyByMeasuredLines()
    {
        StudioCoverageLine[] lines = [new(1, 0), new(2, 0), new(5, 0), new(6, 3), new(7, 0), new(20, 0)];
        Assert.Equal([new LineRange(1, 5), new LineRange(7, 20)], CoverageTools.Ranges(lines, l => l.Hits == 0));
        Assert.Empty(CoverageTools.Ranges([], l => true));
        var counts = CoverageTools.Counts([new(1, 1, 1, 2), new(2, 0, 0, 2), new(3, 1)]);
        Assert.Equal((2, 3, 66.7, 1, 4), (counts.Covered, counts.Coverable, counts.Percent, counts.CoveredBranches!.Value, counts.Branches!.Value));
        Assert.Equal(100, CoverageTools.Counts([]).Percent);
    }

    [Fact]
    public async Task TextSearchIsPagedAndAnInvalidPatternIsExplained()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide)
        {
            Found = new([.. Enumerable.Range(1, 30).Select(i => new StudioTextMatch(i % 2 == 0 ? ide.Cart : ide.View, i, 3, 4, 2, "    Cart " + new string('x', 400)))], 12, true, "2 large files"),
        };
        await using var test = await McpTestServer.StartAsync(hosts.Providers());
        var agent = await test.ConnectAsync();

        var page = await agent.CallAsync("search_text", new { query = "Cart", matchCase = true, wholeWord = true, include = "*.cs; *.xaml", exclude = " ", limit = 10 });
        Assert.Equal("search Cart regex=False case=True word=True include=*.cs; *.xaml exclude=", hosts.Calls[^1]);
        Assert.Equal(30, page.GetProperty("total").GetInt32());
        Assert.Equal(60, page.GetProperty("matches").GetInt32());
        Assert.Equal(2, page.GetProperty("files").GetInt32());
        Assert.Equal(10, page.Items("results").Count());
        Assert.Equal(10, page.GetProperty("nextOffset").GetInt32());
        Assert.StartsWith("Cart xxx", page.Items("results").First().Str("text"));
        Assert.Contains("more characters", page.Items("results").First().Str("text"));
        Assert.Contains("2,000", page.Str("note"));
        Assert.Contains("Skipped 2 large files", page.Str("note"));

        Assert.Contains("not a valid .NET regular expression", await agent.FailAsync("search_text", new { query = "(unclosed", regex = true }));
        Assert.Contains("Give the text", await agent.FailAsync("search_text", new { query = " " }));
        hosts.Found = new([], 40, false);
        Assert.Contains("No match in 40 files", (await agent.CallAsync("search_text", new { query = "Nothing" })).Str("note"));
    }

    [Fact]
    public async Task TasksAreListedRunWithTheirOutputAndStopped()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide);
        await using var test = await McpTestServer.StartAsync(hosts.Providers(), allowLaunch: true);
        var agent = await test.ConnectAsync();

        var list = await agent.CallAsync("tasks_list");
        Assert.Equal(["build", "watch"], list.Items("tasks").Select(t => t.Str("label")));
        Assert.Equal("build (default)", list.Items("tasks").First().Str("group"));
        Assert.Single(list.Items("fileProblems"));
        Assert.Equal(3, (await agent.CallAsync("tasks_list", new { includeHidden = true })).GetProperty("total").GetInt32());

        var run = await agent.CallAsync("tasks_run", new { label = " build ", tail = 2 });
        Assert.Equal("run build wait=True tail=2", hosts.Calls[^1]);
        Assert.Equal("failed", run.Str("state"));
        Assert.Equal(1, run.GetProperty("exitCode").GetInt32());
        Assert.Equal(["line 99", "line 100"], run.Items("output").Select(l => l.GetString()));
        Assert.Equal(100, run.GetProperty("outputLines").GetInt32());
        Assert.Equal("error", run.Items("problems").First().Str("severity"));
        Assert.Contains("problems lists", run.Str("note"));

        Assert.Contains("background", (await agent.CallAsync("tasks_status", new { label = "watch", tail = 1000 })).Str("note"));
        Assert.Equal("status watch tail=500", hosts.Calls[^1]);
        Assert.Contains("is being stopped", (await agent.CallAsync("tasks_cancel", new { label = "watch" })).Str("message"));
        Assert.Contains("was not running", (await agent.CallAsync("tasks_cancel", new { label = "build" })).Str("message"));
        Assert.Contains("No task is labeled 'nope'", await agent.FailAsync("tasks_run", new { label = "nope" }));
        Assert.Contains("Give the task's label", await agent.FailAsync("tasks_status", new { label = "" }));
    }

    [Fact]
    public async Task PackagesShowTheLatestVersionOnlyWhenThePaneFoundANewerOne()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide);
        await using var test = await McpTestServer.StartAsync(hosts.Providers(), allowControl: false);
        var agent = await test.ConnectAsync();

        var all = await agent.CallAsync("packages_list");
        Assert.Equal("packages transitive=False", hosts.Calls[^1]);
        var rows = all.Items("packages").ToArray();
        Assert.Equal(["Newtonsoft.Json", "Serilog", "xunit"], rows.Select(r => r.Str("package")));
        Assert.Equal("13.0.3", rows[0].Str("latest"));
        Assert.False(rows[1].TryGetProperty("latest", out _));
        Assert.Equal("High", rows[0].Items("vulnerabilities").Single().Str("severity"));
        Assert.Equal("Legacy", rows[1].Str("deprecated"));
        Assert.False(all.TryGetProperty("vulnerabilitiesChecked", out _));
        Assert.Equal("the solution", all.Str("updatesChecked"));

        Assert.Equal(["Newtonsoft.Json"], (await agent.CallAsync("packages_list", new { onlyOutdated = true })).Items("packages").Select(r => r.Str("package")));
        var flagged = await agent.CallAsync("packages_list", new { onlyFlagged = true });
        Assert.Equal(2, flagged.GetProperty("total").GetInt32());
        Assert.Contains("has not checked", flagged.Str("note"));
        Assert.Equal(["xunit"], (await agent.CallAsync("packages_list", new { project = "Shop.Tests" })).Items("packages").Select(r => r.Str("package")));
        var transitive = await agent.CallAsync("packages_list", new { includeTransitive = true, package = "json" });
        Assert.Equal(2, transitive.GetProperty("total").GetInt32());
        Assert.Equal("packages transitive=True", hosts.Calls[^1]);
        Assert.Contains("Shop, Shop.Tests", await agent.FailAsync("packages_list", new { project = "Nope" }));
    }

    [Fact]
    public async Task GitIsReadInBoundsAndOnlyChangedFilesAreDiffed()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide);
        await using var test = await McpTestServer.StartAsync(hosts.Providers(), allowControl: false);
        var agent = await test.ConnectAsync();

        var status = await agent.CallAsync("git_status");
        Assert.Equal("main", status.Str("branch"));
        Assert.Equal(2, status.GetProperty("ahead").GetInt32());
        var changes = status.Items("changes").ToArray();
        Assert.Equal(("modified", "modified"), (changes[0].Str("staged"), changes[0].Str("unstaged")));
        Assert.Equal("untracked", changes[1].Str("unstaged"));
        Assert.False(changes[1].TryGetProperty("staged", out _));
        Assert.Equal("conflict", changes[2].Str("unstaged"));
        Assert.False(changes[2].TryGetProperty("staged", out _));
        Assert.Equal(("renamed", "src/Old.cs"), (changes[3].Str("staged"), changes[3].Str("from")));

        var one = await agent.CallAsync("git_diff", new { path = "src/Shop/Cart.cs", staged = true });
        Assert.Equal("diff src/Shop/Cart.cs staged=True", hosts.Calls[^1]);
        Assert.Single(one.Items("files"));
        var byFullPath = await agent.CallAsync("git_diff", new { path = ide.Cart, maxChars = 1000 });
        var cut = byFullPath.Items("files").Single();
        Assert.True(cut.GetProperty("truncated").GetBoolean());
        Assert.True(cut.Str("patch").Length < 1100);
        Assert.Contains("has no changes in Git", await agent.FailAsync("git_diff", new { path = "src/Shop/CartView.xaml" }));
        Assert.Contains("nothing staged", (await agent.CallAsync("git_diff", new { path = "new.txt", staged = true })).Str("note"));

        hosts.PatchLength = 90_000;
        var everything = await agent.CallAsync("git_diff", new { maxChars = 100_000 });
        // 200,000 characters hold the first three; the rest are named for asking one by one.
        Assert.Equal(3, everything.Items("files").Count());
        Assert.Equal(["src/Shop/New.cs"], everything.Items("left").Select(l => l.GetString()));

        var log = await agent.CallAsync("git_log", new { offset = 1, limit = 2 });
        Assert.Equal("log skip=1 count=3", hosts.Calls[^1]);
        Assert.Equal(["c2", "c3"], log.Items("commits").Select(c => c.Str("id")));
        Assert.Equal(3, log.GetProperty("nextOffset").GetInt32());
        Assert.True(log.Items("commits").First().GetProperty("merge").GetBoolean());

        hosts.Repository = false;
        Assert.Contains("not in a Git repository", await agent.FailAsync("git_status"));
    }

    [Fact]
    public void APatchIsCutAtALineEnd()
    {
        var (patch, truncated) = GitTools.Cut("one\ntwo\nthree\n", 9);
        Assert.True(truncated);
        Assert.StartsWith("one\ntwo\n…", patch);
        Assert.Equal(("short", false), GitTools.Cut("short", 9));
    }

    [Fact]
    public async Task SavedRequestsAreSentWithCredentialsLeftOut()
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide);
        await using var test = await McpTestServer.StartAsync(hosts.Providers());
        var agent = await test.ConnectAsync();

        var list = await agent.CallAsync("api_requests_list", new { text = "orders" });
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal("{{base}}/orders", list.Items("requests").Single().Str("url"));
        Assert.Equal(["Local", "Staging"], list.Items("environments").Select(e => e.GetString()));
        Assert.Equal("Local", list.Str("activeEnvironment"));

        var sent = await agent.CallAsync("api_send", new { requestId = "r1", environment = "Staging", maxBodyChars = 10 });
        Assert.Equal("send r1 env=Staging", hosts.Calls[^1]);
        Assert.Equal(200, sent.GetProperty("status").GetInt32());
        var headers = sent.Items("headers").ToDictionary(h => h.Str("name"), h => h.Str("value"));
        Assert.Equal("application/json", headers["Content-Type"]);
        Assert.Equal("(redacted)", headers["Set-Cookie"]);
        Assert.Equal("(redacted)", headers["X-Api-Key"]);
        Assert.Equal("(redacted)", headers["Authorization"]);
        Assert.DoesNotContain("s3cr3t", sent.GetRawText(), StringComparison.Ordinal);
        Assert.True(sent.GetProperty("bodyTruncated").GetBoolean());
        Assert.Equal(1, sent.GetProperty("testsFailed").GetInt32());
        Assert.Equal(["token"], sent.Items("captured").Select(c => c.GetString()));

        await agent.CallAsync("api_send", new { requestId = "r1", environment = "None" });
        Assert.Equal("send r1 env=", hosts.Calls[^1]);
        await agent.CallAsync("api_send", new { requestId = "r1" });
        Assert.Equal("send r1 env=(active)", hosts.Calls[^1]);
        Assert.Contains("No saved request has the id", await agent.FailAsync("api_send", new { requestId = "nope" }));
    }

    [Theory]
    [InlineData("r1", "GET", true)]
    [InlineData("r6", "HEAD", true)]
    [InlineData("r7", "OPTIONS", true)]
    [InlineData("r8", "GET", true)]
    [InlineData("r2", "POST", false)]
    [InlineData("r3", "PUT", false)]
    [InlineData("r4", "PATCH", false)]
    [InlineData("r5", "DELETE", false)]
    [InlineData("r9", "DELETE", false)]
    public async Task OnlyRequestsThatReadAreSentWithoutStartPrograms(string requestId, string method, bool reads)
    {
        using var ide = new FakeIde();
        var hosts = new FakeWorkspaceHosts(ide);
        await using (var control = await McpTestServer.StartAsync(hosts.Providers()))
        {
            var agent = await control.ConnectAsync();
            if (reads)
            {
                Assert.Equal(method, (await agent.CallAsync("api_send", new { requestId })).Str("method"));
                Assert.Equal($"send {requestId} env=(active)", Assert.Single(hosts.Calls));
            }
            else
            {
                string error = await agent.FailAsync("api_send", new { requestId });
                Assert.Contains($"This request is a {method} and can change data on its server", error, StringComparison.Ordinal);
                Assert.Contains("Settings > Agents by turning on Start programs", error, StringComparison.Ordinal);
                Assert.DoesNotContain(hosts.Calls, c => c.StartsWith("send", StringComparison.Ordinal));
            }
        }

        hosts.Calls.Clear();
        await using var launch = await McpTestServer.StartAsync(hosts.Providers(), allowLaunch: true);
        var trusted = await launch.ConnectAsync();
        Assert.Equal(method, (await trusted.CallAsync("api_send", new { requestId })).Str("method"));
        Assert.Equal($"send {requestId} env=(active)", Assert.Single(hosts.Calls));
    }

    [Theory]
    [InlineData("Authorization", true)]
    [InlineData("set-cookie", true)]
    [InlineData("X-Api-Key", true)]
    [InlineData("X-Session-Id", true)]
    [InlineData("x-amz-security-token", true)]
    [InlineData("Content-Type", false)]
    [InlineData("ETag", false)]
    public void CredentialHeadersAreRecognized(string name, bool sensitive) => Assert.Equal(sensitive, ApiClientTools.IsSensitive(name));
}

/// <summary>Every host of the workspace tools, answering with what a test put in and noting what it was asked.</summary>
internal sealed class FakeWorkspaceHosts(FakeIde ide) : ICodeActionsHost, ICoverageHost, ISearchHost, ITaskRunnerHost, IPackagesHost, IGitHost, IApiClientHost
{
    public List<string> Calls { get; } = [];

    public IMcpToolProvider[] Providers() =>
    [
        new StudioToolProvider(ide), new CodeActionToolProvider(this, ide), new CoverageToolProvider(this, ide, ide), new SearchToolProvider(this),
        new TaskRunnerToolProvider(this), new PackageToolProvider(this, ide), new GitToolProvider(this, ide), new ApiClientToolProvider(this),
    ];

    private void Note(string call)
    {
        lock (Calls) Calls.Add(call);
    }

    // ------------------------------------------------------------------ Quick actions

    public StudioCodeActions Actions { get; set; } = new(1, []);
    public CodeActionOutcome? Applied { get; set; }
    public string? ApplyError { get; set; }

    public Task<StudioCodeActions> GetCodeActionsAsync(CodeRange range, CancellationToken cancellationToken)
    {
        Note($"actions {range.Path} {range.Line}:{range.Column}-{range.EndLine}:{range.EndColumn}");
        return Task.FromResult(Actions);
    }

    public Task<CodeActionOutcome> ApplyCodeActionAsync(string path, long version, string id, bool saveDocuments, CancellationToken cancellationToken)
    {
        Note($"apply {path} {version} {id} save={saveDocuments}");
        return ApplyError is { } error ? Task.FromException<CodeActionOutcome>(new InvalidOperationException(error)) : Task.FromResult(Applied!);
    }

    // ------------------------------------------------------------------ Coverage

    public StudioCoverage? Coverage { get; set; }
    public bool Edited { get; set; }

    public Task<StudioCoverage?> GetCoverageAsync(CancellationToken cancellationToken) => Task.FromResult(Coverage);
    public Task<bool> IsEditedSinceAsync(string path, CancellationToken cancellationToken) => Task.FromResult(Edited);

    public Task<StudioCoverageRun> RunAsync(IReadOnlyList<StudioTestChoice> choices, bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken)
    {
        Note("coverage " + string.Join("; ", choices.Select(c => $"{c.ProjectPath}|{c.ClassName}|{c.Method}")) + $" save={saveDocuments}");
        return Task.FromResult(new StudioCoverageRun(true, Coverage is not null, false, "4 tests passed", []));
    }

    // ------------------------------------------------------------------ Search

    public StudioTextSearch Found { get; set; } = new([], 0, false);

    public Task<StudioTextSearch> SearchAsync(StudioTextQuery query, CancellationToken cancellationToken)
    {
        Note($"search {query.Query} regex={query.Regex} case={query.MatchCase} word={query.WholeWord} include={query.Include} exclude={query.Exclude}");
        return Task.FromResult(Found);
    }

    // ------------------------------------------------------------------ Tasks

    private StudioTaskInfo[] TaskInfos() =>
    [
        new("build", "dotnet build", "Builds the solution", "build", true, "shared", false, false, ["restore"], StudioTaskState.Failed, 1,
            [FakeIde.Problem("Warning", "CS0168", "unused", ide.Cart, 3, 5), FakeIde.Problem("Error", "CS0103", "missing", ide.Cart, 4, 9)]),
        new("watch", "dotnet watch", "", "", false, "vscode", true, false, [], StudioTaskState.Running, null, []),
        new("restore", "dotnet restore", "", "", false, "shared", false, true, [], StudioTaskState.Idle, null, []),
    ];

    public Task<StudioTaskCatalog> GetTasksAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new StudioTaskCatalog(TaskInfos(), [".vscode/tasks.json: 'lint' has no command."], "3 tasks"));

    private StudioTaskRun RunOf(string label, int tail)
    {
        var task = TaskInfos().FirstOrDefault(t => t.Label == label) ?? throw new InvalidOperationException($"No task is labeled '{label}'.");
        var output = Enumerable.Range(1, 100).Select(i => "line " + i).ToArray();
        return new(task, output[^Math.Min(tail, output.Length)..], output.Length);
    }

    public Task<StudioTaskRun> GetTaskAsync(string label, int tail, CancellationToken cancellationToken)
    {
        Note($"status {label} tail={tail}");
        return Task.FromResult(RunOf(label, tail));
    }

    public Task<StudioTaskRun> RunAsync(string label, bool wait, int tail, CancellationToken cancellationToken)
    {
        Note($"run {label} wait={wait} tail={tail}");
        return Task.FromResult(RunOf(label, tail));
    }

    public Task<bool> StopAsync(string label, CancellationToken cancellationToken) => Task.FromResult(label == "watch");

    // ------------------------------------------------------------------ Packages

    public Task<StudioPackages> GetPackagesAsync(bool includeTransitive, CancellationToken cancellationToken)
    {
        Note($"packages transitive={includeTransitive}");
        return Task.FromResult(new StudioPackages([
            new(ide.ShopProject, "Serilog", "3.0.0", "3.0.0", false, ["net10.0"], "3.0.0", "Legacy", []),
            new(ide.ShopProject, "Newtonsoft.Json", "13.0.1", "13.0.1", false, ["net10.0"], "13.0.3", null, [new("High", "https://example.test/advisory")]),
            new(ide.ShopProject, "System.Text.Json", null, "8.0.0", true, ["net10.0"], null, null, []),
            new(ide.TestsProject, "xunit", "2.9.0", "2.9.0", false, ["net10.0"], null, null, []),
        ], "the solution", null, []));
    }

    // ------------------------------------------------------------------ Git

    public bool Repository { get; set; } = true;
    public int PatchLength { get; set; } = 3000;

    public Task<StudioGitStatus?> GetStatusAsync(CancellationToken cancellationToken) => Task.FromResult(Repository
        ? new StudioGitStatus(ide.Folder, "main", "origin/main", 2, 0, null, [
            new("src/Shop/Cart.cs", null, 'M', 'M'), new("new.txt", null, '?', '?'), new("src/Shop/Merge.cs", null, 'U', 'U'), new("src/Shop/New.cs", "src/Old.cs", 'R', 'M'),
        ])
        : null);

    public Task<StudioGitDiff> GetDiffAsync(StudioGitChange change, bool staged, CancellationToken cancellationToken)
    {
        Note($"diff {change.Path} staged={staged}");
        string patch = string.Concat(Enumerable.Repeat("+ a line of the patch\n", PatchLength / 21 + 1));
        return Task.FromResult(new StudioGitDiff(change.Path, patch, null));
    }

    public Task<IReadOnlyList<StudioGitCommit>> GetLogAsync(int skip, int count, CancellationToken cancellationToken)
    {
        Note($"log skip={skip} count={count}");
        IReadOnlyList<StudioGitCommit> commits = [.. Enumerable.Range(1, 10).Skip(skip).Take(count).Select(i => new StudioGitCommit("c" + i, "Ann", DateTimeOffset.Now.AddDays(-i), "Change " + i, i == 1 ? "HEAD -> main" : null, i == 2 ? 2 : 1))];
        return Task.FromResult(commits);
    }

    // ------------------------------------------------------------------ API client

    public Task<StudioApiCatalog> GetRequestsAsync(CancellationToken cancellationToken) => Task.FromResult(new StudioApiCatalog(
        [new("r1", "List orders", "GET", "{{base}}/orders", "Shop API", null, 2), new("r2", "Log in", "POST", "{{base}}/login", "Shop API", "Auth", 0)],
        ["Local", "Staging"], "Local"));

    /// <summary>The method each saved request has, as saved: the host judges it, not anything the agent passes.</summary>
    private static readonly Dictionary<string, string> SavedMethods = new()
    {
        ["r1"] = "GET", ["r2"] = "POST", ["r3"] = "put", ["r4"] = "Patch", ["r5"] = "DELETE", ["r6"] = "head", ["r7"] = "Options", ["r8"] = "gEt", ["r9"] = "delete",
    };

    public Task<StudioApiResponse> SendAsync(string requestId, string? environment, Func<string, string?> refusal, CancellationToken cancellationToken)
    {
        if (!SavedMethods.TryGetValue(requestId, out var method)) throw new InvalidOperationException($"No saved request has the id '{requestId}'.");
        if (refusal(method) is { } refused) throw new InvalidOperationException(refused);
        Note($"send {requestId} env={environment ?? "(active)"}");
        return Task.FromResult(new StudioApiResponse(method.ToUpperInvariant(), "https://staging.example.test/orders", 200, "OK", 41,
            [new("Content-Type", "application/json"), new("Set-Cookie", "session=s3cr3t"), new("X-Api-Key", "s3cr3t"), new("Authorization", "Bearer s3cr3t")],
            "application/json", "[{\"id\":1},{\"id\":2}]", false, [new("status is 200", true, null), new("has three", false, "Expected 3, got 2")], ["token"], [], null));
    }
}
