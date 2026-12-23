using System.Reflection;
using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The tools for affected tests, code structure, code metrics, fixing a diagnostic everywhere, build timing and project structure as an agent
/// meets them: a real server over HTTP and hosts that answer with what each test put in.
/// </summary>
public sealed class McpAnalysisToolsTests
{
    private static readonly string[] Tools = ["tests_affected", "code_type_hierarchy", "code_callers", "code_metrics", "code_fix_all", "build_timing", "project_dependencies", "project_properties"];

    private static IMcpToolProvider[] Providers(FakeIde ide, FakeAnalysisHosts analysis, FakeWorkspaceHosts workspace) =>
        [new TestImpactToolProvider(analysis, ide), new CodeInsightToolProvider(analysis, ide, ide, workspace, ide), new ProjectInsightToolProvider(analysis, ide)];

    // ------------------------------------------------------------------ Every tool of the server

    [Fact]
    public async Task EveryToolOfTheServerHasAUniqueNameADescriptionAndSchemas()
    {
        using var ide = new FakeIde();
        var workspace = new FakeWorkspaceHosts(ide);
        var analysis = new FakeAnalysisHosts(ide);
        // Every tool set the application registers. The hosts behind the WPF tools are never called here, only asked for their tools.
        IMcpToolProvider[] all = [.. ide.Providers(), .. workspace.Providers().Skip(1), .. Providers(ide, analysis, workspace),
            new WpfToolProvider(DispatchProxy.Create<IWpfHost, Unused>(), ide, ide), new UsageToolProvider(DispatchProxy.Create<IUsageHost, Unused>(), ide), new TracingToolProvider(new StubProfiler()), new MemoryToolProvider(new StubMemory())];
        await using var test = await McpTestServer.StartAsync(all, allowBuild: true, allowLaunch: true);
        var tools = await (await test.ConnectAsync()).ListToolsAsync();
        var duplicates = tools.GroupBy(t => t.Name).Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
        Assert.Empty(duplicates);
        Assert.Superset(Tools.ToHashSet(), tools.Select(t => t.Name).ToHashSet());
        Assert.All(tools, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description), t.Name);
            Assert.Equal(JsonValueKind.Object, t.ProtocolTool.InputSchema.ValueKind);
            Assert.NotNull(t.ProtocolTool.OutputSchema);
        });
    }

    [Fact]
    public async Task OnlyFixAllNeedsControlAndOnlyRunningAffectedTestsNeedsBuild()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide);
        await using (var readOnly = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)), allowControl: false))
        {
            var agent = await readOnly.ConnectAsync();
            var names = (await agent.ListToolsAsync()).Select(t => t.Name).ToHashSet();
            Assert.Equal(Tools.Where(name => name != "code_fix_all").ToHashSet(), names);
            // Listing the affected tests is a read; running them is refused before anything runs.
            analysis.Affected = new(StudioAffectedBaseline.LastTestRun, [new(ide.TestsProject, "Shop.Tests.CartTests", "Adds")], [ide.Cart], 1, true, null);
            Assert.Single((await agent.CallAsync("tests_affected")).Items("tests"));
            Assert.Contains("Build and test level", await agent.FailAsync("tests_affected", new { run = true }));
            Assert.DoesNotContain(ide.Calls, call => call.StartsWith("tests run", StringComparison.Ordinal));
        }
        await using var control = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var tools = await (await control.ConnectAsync()).ListToolsAsync();
        Assert.Contains(tools, t => t.Name == "code_fix_all");
        Assert.All(tools.Where(t => t.Name is not ("code_fix_all" or "tests_affected")), t => Assert.True(t.ProtocolTool.Annotations!.ReadOnlyHint, t.Name));
    }

    // ------------------------------------------------------------------ Tests

    [Fact]
    public async Task AffectedTestsComeWithTheirPlaceTraitsOutcomeAndTheChanges()
    {
        using var ide = new FakeIde();
        string order = ide.Write("src/Shop/Order.cs", "class Order {}");
        ide.Tests = ide.Tests with { Tests = [.. ide.Tests.Tests.Select(t => t.Method == "Removes" ? t with { Traits = ["Category: Slow"] } : t)] };
        var analysis = new FakeAnalysisHosts(ide)
        {
            Affected = new(StudioAffectedBaseline.LastCommit, [new(ide.TestsProject, "Shop.Tests.CartTests", "Removes"), new(ide.TestsProject, "Shop.Tests.CartTests", "Adds"), new(ide.TestsProject, "Shop.Tests.Generated", "Made")],
                [order, ide.Cart], 1, false, "The search stopped narrowing."),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)), allowBuild: true);
        var agent = await test.ConnectAsync();

        var found = await agent.CallAsync("tests_affected", new { since = "last_commit" });
        Assert.Equal("affected LastCommit", analysis.Calls.Single());
        Assert.Equal("last_commit", found.Str("baseline"));
        Assert.Equal(3, found.GetProperty("total").GetInt32());
        Assert.False(found.GetProperty("narrowed").GetBoolean());
        var rows = found.Items("tests").ToArray();
        Assert.Equal(["Adds", "Removes", "Made"], rows.Select(r => r.Str("method")));
        Assert.Equal("failed", rows[1].Str("outcome"));
        Assert.Equal(["Category: Slow"], rows[1].Items("traits").Select(t => t.GetString()));
        Assert.Equal(10, rows[0].GetProperty("line").GetInt32());
        // A test only the language service knows (a generated one) is still listed, as not run.
        Assert.Equal("not_run", rows[2].Str("outcome"));
        Assert.Equal([ide.Cart, order], found.Items("changed").Select(c => c.GetString()));
        Assert.Equal("The search stopped narrowing.", found.Str("status"));
        Assert.Contains("run set to true", found.Str("note"));
        Assert.DoesNotContain(ide.Calls, call => call.StartsWith("tests run", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AffectedTestsAreBoundedAndNothingAffectedRunsNothing()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide)
        {
            Affected = new(StudioAffectedBaseline.LastTestRun, [.. Enumerable.Range(0, 30).Select(i => new StudioTestChoice(ide.TestsProject, "Shop.Tests.ManyTests", "Case" + i.ToString("00")))],
                [.. Enumerable.Range(0, 70).Select(i => Path.Combine(ide.Folder, $"File{i}.cs"))], 1, true, null),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)), allowBuild: true);
        var agent = await test.ConnectAsync();

        var bounded = await agent.CallAsync("tests_affected", new { max = 5 });
        Assert.Equal(5, bounded.Items("tests").Count());
        Assert.Equal(30, bounded.GetProperty("total").GetInt32());
        Assert.Equal(50, bounded.Items("changed").Count());
        Assert.Equal(70, bounded.GetProperty("changedFiles").GetInt32());
        Assert.True(bounded.GetProperty("truncated").GetBoolean());
        Assert.Contains("25 more", bounded.Str("note"));

        analysis.Affected = new(StudioAffectedBaseline.LastTestRun, [], [], 0, true, "Nothing changed since the tests last ran, so no test is affected.");
        var none = await agent.CallAsync("tests_affected", new { run = true });
        Assert.Empty(none.Items("tests"));
        Assert.False(none.TryGetProperty("run", out _));
        Assert.Contains("nothing was run", none.Str("note"));
        Assert.DoesNotContain(ide.Calls, call => call.StartsWith("tests run", StringComparison.Ordinal));

        analysis.Error = "The language service is not running, so the affected tests are not known.";
        Assert.Contains("not running", await agent.FailAsync("tests_affected"));
    }

    [Fact]
    public async Task RunningAffectedTestsGoesThroughTheTestsPaneAsTestsRunDoes()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide)
        {
            Affected = new(StudioAffectedBaseline.LastTestRun, [new(ide.TestsProject, "Shop.Tests.CartTests", "Adds"), new(ide.TestsProject, "Shop.Tests.CartTests", "Removes")], [ide.Cart], 1, true, null),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)), allowBuild: true);
        var agent = await test.ConnectAsync();

        var ran = await agent.CallAsync("tests_affected", new { run = true });
        Assert.Equal("tests run Shop.Tests:Shop.Tests.CartTests:Adds | Shop.Tests:Shop.Tests.CartTests:Removes", ide.Calls.Single(call => call.StartsWith("tests run", StringComparison.Ordinal)));
        var run = ran.GetProperty("run");
        Assert.True(run.GetProperty("completed").GetBoolean());
        Assert.Equal(1, run.GetProperty("failed").GetInt32());
        Assert.Equal("Removes", run.Items("failures").Single().Str("method"));
        // The same refusal as tests_run while a document is unsaved and saving is not allowed.
        ide.Unsaved.Add(ide.Cart);
        Assert.Contains("unsaved", await agent.FailAsync("tests_affected", new { run = true }), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestsListShowsTraitsAndFiltersByThem()
    {
        using var ide = new FakeIde();
        ide.Tests = ide.Tests with { Tests = [.. ide.Tests.Tests.Select(t => t.Method == "Adds" ? t with { Traits = ["Category: Fast", "Owner: Shop"] } : t)] };
        await using var test = await McpTestServer.StartAsync(ide.Providers());
        var agent = await test.ConnectAsync();

        var all = await agent.CallAsync("tests_list");
        Assert.Equal(["Category: Fast", "Owner: Shop"], all.Items("tests").First().Items("traits").Select(t => t.GetString()));
        Assert.False(all.Items("tests").Last().TryGetProperty("traits", out _));
        Assert.Equal(2, (await agent.CallAsync("tests_list", new { trait = "category" })).GetProperty("total").GetInt32());
        Assert.Equal(2, (await agent.CallAsync("tests_list", new { trait = "Owner: Shop" })).GetProperty("total").GetInt32());
        Assert.Equal(0, (await agent.CallAsync("tests_list", new { trait = "Category: Slow" })).GetProperty("total").GetInt32());
    }

    // ------------------------------------------------------------------ Type hierarchy and callers

    [Fact]
    public async Task ATypeHierarchyIsListedInTreeOrderAndCutAtMax()
    {
        using var ide = new FakeIde();
        ide.Symbol("Cart", "Class", "Shop", ide.Cart, 2, 14);
        var analysis = new FakeAnalysisHosts(ide)
        {
            Hierarchy = new("Shop.Cart", "T:Shop.Cart", [
                new("object", "T:System.Object", "Class", TypeHierarchyRelation.Base, 0, -1, null, "System.Runtime", []),
                new("Cart", "T:Shop.Cart", "Class", TypeHierarchyRelation.Self, 1, 0, new(ide.Cart, 0, 4, 2, 14), null, ["ToString()"]),
                new("BigCart", "T:Shop.BigCart", "Class", TypeHierarchyRelation.Derived, 2, 1, new(ide.Cart, 0, 7, 9, 14), null, []),
                new("ICart", "T:Shop.ICart", "Interface", TypeHierarchyRelation.Interface, 0, -1, new(ide.Cart, 0, 5, 20, 18), null, []),
            ]),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var tree = await agent.CallAsync("code_type_hierarchy", new { symbol = "Shop.Cart" });
        Assert.Equal($"hierarchy {ide.Cart}:2:14", analysis.Calls.Single());
        var rows = tree.Items("types").ToArray();
        Assert.Equal(["base", "self", "derived", "interface"], rows.Select(r => r.Str("relation")));
        Assert.Equal("System.Runtime", rows[0].Str("assembly"));
        Assert.Equal(1, rows[2].GetProperty("parent").GetInt32());
        Assert.Equal(["ToString()"], rows[1].Items("members").Select(m => m.GetString()));
        Assert.Equal("interface", rows[3].Str("kind"));

        var cut = await agent.CallAsync("code_type_hierarchy", new { path = "src/Shop/Cart.cs", line = 2, column = 14, max = 2 });
        Assert.Equal(2, cut.Items("types").Count());
        Assert.True(cut.GetProperty("truncated").GetBoolean());
        Assert.Contains("2 more", cut.Str("note"));

        Assert.Contains("Say which symbol", await agent.FailAsync("code_type_hierarchy", new { path = "src/Shop/Cart.cs" }));
        Assert.Contains("outside the folder", await agent.FailAsync("code_type_hierarchy", new { path = Path.Combine(Path.GetTempPath(), "Elsewhere.cs"), line = 1, column = 1 }));
        analysis.Hierarchy = new("", null, [], Status: "There is no type at that place.");
        Assert.Equal("There is no type at that place.", (await agent.CallAsync("code_type_hierarchy", new { path = ide.Cart, line = 1, column = 1 })).Str("note"));
    }

    [Fact]
    public async Task CallersAreListedByPlaceWithWhatTheyGoThroughAndBounded()
    {
        using var ide = new FakeIde();
        string order = ide.Write("src/Shop/Order.cs", "class Order {}");
        var analysis = new FakeAnalysisHosts(ide)
        {
            Callers = new("Cart.Total", "M:Shop.Cart.Total", [
                new(new(order, 0, 5, 12, 9, LineText: "    var sum = cart.Total();", ProjectName: "Shop"), "Order.Sum", "M:Shop.Order.Sum", "ICart.Total"),
                new(new(ide.Cart, 0, 5, 8, 16, LineText: "        return Total() + 1;"), "Cart.Plus", "M:Shop.Cart.Plus"),
                .. Enumerable.Range(0, 10).Select(i => new CallSite(new(order, 0, 5, 30 + i, 9), "Order.Many" + i, null)),
            ]),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var callers = await agent.CallAsync("code_callers", new { path = "src/Shop/Cart.cs", line = 4, column = 16, max = 3 });
        Assert.Equal($"callers {ide.Cart}:4:16", analysis.Calls.Single());
        Assert.Equal("Cart.Total", callers.Str("member"));
        Assert.Equal(12, callers.GetProperty("total").GetInt32());
        Assert.Equal(2, callers.GetProperty("files").GetInt32());
        var rows = callers.Items("callers").ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal("Cart.Plus", rows[0].Str("caller"));
        Assert.Equal("return Total() + 1;", rows[0].Str("text"));
        Assert.Equal("ICart.Total", rows[1].Str("through"));
        Assert.True(callers.GetProperty("truncated").GetBoolean());
        Assert.Contains("9 more", callers.Str("note"));

        Assert.Contains("1-based", await agent.FailAsync("code_callers", new { path = ide.Cart, line = 0, column = 1 }));
        analysis.Callers = new("Cart.Total", null, []);
        Assert.Contains("Nothing in the solution calls it", (await agent.CallAsync("code_callers", new { path = ide.Cart, line = 4, column = 16 })).Str("note"));
    }

    // ------------------------------------------------------------------ Code metrics

    [Fact]
    public async Task CodeMetricsListOneLevelInTheOrderAskedWithHotspotsAtThatLevel()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide) { Metrics = Metrics(ide) };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var members = await agent.CallAsync("code_metrics");
        Assert.Equal("metrics * * hotspots=False", analysis.Calls.Single());
        Assert.Equal(["Checkout", "Total", "Add"], members.Items("metrics").Select(m => m.Str("name")));
        var worst = members.Items("metrics").First();
        Assert.Equal("member", worst.Str("level"));
        Assert.Equal("Cart", worst.Str("container"));
        Assert.Equal("too complex", worst.Str("attention"));
        Assert.Equal(12, members.GetProperty("files").GetInt32());
        Assert.False(members.TryGetProperty("hotspots", out _));

        var types = await agent.CallAsync("code_metrics", new { project = "Shop", level = "type", sortBy = "complexity", hotspots = true });
        Assert.Equal($"metrics {ide.ShopProject} * hotspots=True", analysis.Calls[^1]);
        Assert.Equal(["Cart"], types.Items("metrics").Select(m => m.Str("name")));
        Assert.Equal(["Cart"], types.Items("hotspots").Select(h => h.Str("name")));
        Assert.Equal("2026-11-30", types.Items("hotspots").Single().Str("lastChanged"));
        Assert.Equal(40, types.GetProperty("commits").GetInt32());

        var attention = await agent.CallAsync("code_metrics", new { path = "src/Shop/Cart.cs", onlyAttention = true });
        Assert.Equal($"metrics * {ide.Cart} hotspots=False", analysis.Calls[^1]);
        Assert.Equal(["Checkout"], attention.Items("metrics").Select(m => m.Str("name")));
    }

    [Fact]
    public async Task CodeMetricsAreBoundedAndRefuseWhatTheyCannotMeasure()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide) { Metrics = Metrics(ide) with { Problems = ["Shop.Tests: The project does not compile."] } };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var one = await agent.CallAsync("code_metrics", new { max = 1, sortBy = "lines", hotspots = true });
        Assert.Equal(["Checkout"], one.Items("metrics").Select(m => m.Str("name")));
        Assert.Equal(["Checkout"], one.Items("hotspots").Select(h => h.Str("name")));
        Assert.True(one.GetProperty("truncated").GetBoolean());
        Assert.Contains("2 more rows", one.Str("note"));
        Assert.Single(one.Items("problems"));

        Assert.Contains("sortBy is", await agent.FailAsync("code_metrics", new { sortBy = "size" }));
        Assert.Contains("not one", await agent.FailAsync("code_metrics", new { path = "src/Shop/CartView.xaml" }));
        Assert.Contains("No project", await agent.FailAsync("code_metrics", new { project = "Nope" }));
        analysis.Metrics = Metrics(ide) with { Hotspots = null, HotspotsNote = "The workspace is not in a Git repository." };
        Assert.Contains("not in a Git repository", (await agent.CallAsync("code_metrics", new { hotspots = true })).Str("note"));
    }

    private static StudioCodeMetrics Metrics(FakeIde ide) => new(
    [
        new(StudioCodeMetricLevel.Project, "Shop", "Project", "Shop", null, null, 0, 70, 30, null, 12, 200, 80, null),
        new(StudioCodeMetricLevel.Type, "Cart", "Class", "Shop", "Shop", ide.Cart, 2, 60, 24, 1, 8, 120, 50, null),
        new(StudioCodeMetricLevel.Member, "Add", "Method", "Shop", "Cart", ide.Cart, 4, 90, 1, null, 1, 3, 1, null),
        new(StudioCodeMetricLevel.Member, "Checkout", "Method", "Shop", "Cart", ide.Cart, 10, 8, 18, null, 6, 60, 30, "too complex"),
        new(StudioCodeMetricLevel.Member, "Total", "Method", "Shop", "Cart", ide.Cart, 8, 55, 3, null, 2, 5, 2, null),
    ], 12, 1, [],
    [
        new(StudioCodeMetricLevel.Member, "Checkout", ide.Cart, 10, 18, 40, new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero), 720),
        new(StudioCodeMetricLevel.Type, "Cart", ide.Cart, 2, 24, 40, new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero), 960),
    ], null, 40);

    // ------------------------------------------------------------------ Fix all

    [Fact]
    public async Task FixAllTakesTheFixOfferedWhereTheDiagnosticIsAndAppliesItThroughTheReview()
    {
        using var ide = new FakeIde();
        var workspace = new FakeWorkspaceHosts(ide)
        {
            Actions = new(5, [new("f1", "Remove unnecessary usings", "Fix"), new("f2", "Remove unnecessary usings › Fix all in document", "Fix"),
                new("f3", "Remove unnecessary usings › Fix all in project", "Fix"), new("f4", "Remove unnecessary usings › Fix all in solution", "Fix")]),
            Applied = new("Remove unnecessary usings › Fix all in project", true, [new(ide.Cart, 2, false, true), new(Path.Combine(ide.Folder, "src/Shop/Order.cs"), 3, false, true)], []),
        };
        ide.FileDiagnostics = new([FakeIde.Problem("Info", "IDE0005", "Using directive is unnecessary.", ide.Cart, 3, 1), FakeIde.Problem("Info", "IDE0005", "Using directive is unnecessary.", ide.Cart, 1, 1)], false, false, null);
        await using var test = await McpTestServer.StartAsync(Providers(ide, new FakeAnalysisHosts(ide), workspace), allowSave: true);
        var agent = await test.ConnectAsync();

        var fixedAll = await agent.CallAsync("code_fix_all", new { id = "IDE0005", scope = "project", path = "src/Shop/Cart.cs" });
        Assert.Equal([$"actions {ide.Cart} 1:1-1:1", $"apply {ide.Cart} 5 f3 save=True"], workspace.Calls);
        Assert.True(fixedAll.GetProperty("applied").GetBoolean());
        Assert.Equal("project", fixedAll.Str("scope"));
        Assert.Equal($"{ide.Cart}:1:1", fixedAll.Str("from"));
        Assert.Equal(2, fixedAll.GetProperty("files").GetInt32());
        Assert.Equal(5, fixedAll.GetProperty("edits").GetInt32());
        Assert.Contains("made and saved", fixedAll.Str("note"));

        // From the Problems list when no file is given; bounded in the files it lists.
        ide.Problems = new([new(FakeIde.Problem("Warning", "IDE0005", "Using directive is unnecessary.", ide.Cart, 7, 1, ide.ShopProject), ProblemOrigin.Live)], true, null, null);
        var solution = await agent.CallAsync("code_fix_all", new { id = "ide0005", scope = "solution", max = 1 });
        Assert.Equal($"apply {ide.Cart} 5 f4 save=True", workspace.Calls[^1]);
        Assert.Single(solution.Items("changes"));
        Assert.True(solution.GetProperty("truncated").GetBoolean());

        workspace.Applied = workspace.Applied with { Applied = false };
        Assert.Contains("declined", (await agent.CallAsync("code_fix_all", new { id = "IDE0005", path = ide.Cart })).Str("note"));
    }

    [Fact]
    public async Task FixAllSaysWhatToPassWhenItCannotChooseAndIsNotOfferedReadOnly()
    {
        using var ide = new FakeIde();
        var workspace = new FakeWorkspaceHosts(ide)
        {
            Actions = new(5, [new("a", "Make static › Fix all in document", "Fix"), new("b", "Suppress CA1822 › Fix all in document", "Fix"), new("c", "Only here", "Fix")]),
            Applied = new("Make static › Fix all in document", true, [new(ide.Cart, 1, false, false)], []),
        };
        ide.FileDiagnostics = new([FakeIde.Problem("Info", "CA1822", "Member can be static.", ide.Cart, 4, 16)], false, false, null);
        await using var test = await McpTestServer.StartAsync(Providers(ide, new FakeAnalysisHosts(ide), workspace));
        var agent = await test.ConnectAsync();

        var ambiguous = await agent.FailAsync("code_fix_all", new { id = "CA1822", path = ide.Cart });
        Assert.Contains("Pass title", ambiguous);
        Assert.Contains("Make static; Suppress CA1822", ambiguous);
        var chosen = await agent.CallAsync("code_fix_all", new { id = "CA1822", path = ide.Cart, title = "make" });
        Assert.Equal($"apply {ide.Cart} 5 a save=False", workspace.Calls[^1]);
        Assert.Contains("left unsaved", chosen.Str("note"));
        Assert.Contains("cannot be applied project-wide", await agent.FailAsync("code_fix_all", new { id = "CA1822", path = ide.Cart, scope = "project" }));
        Assert.Contains("needs path", await agent.FailAsync("code_fix_all", new { id = "CA1822" }));
        Assert.Contains("not reported in Cart.cs", await agent.FailAsync("code_fix_all", new { id = "CS0168", path = ide.Cart }));
        Assert.Contains("Problems list has no", await agent.FailAsync("code_fix_all", new { id = "CS0168", scope = "solution" }));
        Assert.Contains("diagnostic id", await agent.FailAsync("code_fix_all", new { id = " " }));

        await using var readOnly = await McpTestServer.StartAsync(Providers(ide, new FakeAnalysisHosts(ide), workspace), allowControl: false);
        var reader = await readOnly.ConnectAsync();
        Assert.DoesNotContain(await reader.ListToolsAsync(), t => t.Name == "code_fix_all");
        int calls = workspace.Calls.Count;
        // A tool that is not offered is not there to call: the server answers with the protocol's error for an unknown tool.
        await Assert.ThrowsAsync<ModelContextProtocol.McpProtocolException>(async () => await reader.CallToolAsync("code_fix_all", new Dictionary<string, object?> { ["id"] = "CA1822", ["path"] = ide.Cart, ["title"] = "make" }));
        Assert.Equal(calls, workspace.Calls.Count);
    }

    [Fact]
    public async Task FixAllAppliesNoFixThatMayBelongToAnotherDiagnosticAtThePlace()
    {
        using var ide = new FakeIde();
        // Only the unused parameter, reported over the same span, has a repeatable fix; CA1822 has none there.
        var workspace = new FakeWorkspaceHosts(ide)
        {
            Actions = new(5, [new("p1", "Remove unused parameter", "Fix"), new("p2", "Remove unused parameter › Fix all in document", "Fix"), new("p3", "Remove unused parameter › Fix all in solution", "Fix")]),
            Applied = new("Remove unused parameter › Fix all in document", true, [new(ide.Cart, 1, false, false)], []),
        };
        WorkspaceDiagnostic Reported(string id, int line, int column, int start, int length) => new(id, id + " is reported here.", "Info", ide.Cart, line, column, start, length);
        ide.FileDiagnostics = new([Reported("CA1822", 4, 16, 40, 10), Reported("IDE0060", 4, 14, 38, 20)], false, false, null);
        await using var test = await McpTestServer.StartAsync(Providers(ide, new FakeAnalysisHosts(ide), workspace));
        var agent = await test.ConnectAsync();

        var refused = await agent.FailAsync("code_fix_all", new { id = "CA1822", path = ide.Cart });
        Assert.Contains("together with IDE0060", refused);
        Assert.Contains("Remove unused parameter", refused);
        Assert.DoesNotContain(workspace.Calls, call => call.StartsWith("apply", StringComparison.Ordinal));

        // Named by the agent, the fix is applied.
        await agent.CallAsync("code_fix_all", new { id = "CA1822", path = ide.Cart, title = "Remove unused" });
        Assert.Equal($"apply {ide.Cart} 5 p2 save=False", workspace.Calls[^1]);

        // From the Problems list as well: the file's suggestions are read for what shares the place.
        ide.Problems = new([new(Reported("CA1822", 4, 16, 40, 10) with { ProjectPath = ide.ShopProject }, ProblemOrigin.Live)], true, null, null);
        Assert.Contains("together with IDE0060", await agent.FailAsync("code_fix_all", new { id = "CA1822", scope = "solution" }));

        // A place where nothing else is reported is taken first, and its fix applied without a title.
        ide.FileDiagnostics = new([Reported("CA1822", 4, 16, 40, 10), Reported("IDE0060", 4, 14, 38, 20), Reported("CA1822", 9, 17, 120, 6)], false, false, null);
        await agent.CallAsync("code_fix_all", new { id = "CA1822", path = ide.Cart });
        Assert.Equal([$"actions {ide.Cart} 9:17-9:17", $"apply {ide.Cart} 5 p2 save=False"], workspace.Calls[^2..]);
    }

    // ------------------------------------------------------------------ Build timing

    [Fact]
    public async Task BuildTimingListsTheSlowestFirstInSecondsAndPercent()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide)
        {
            Timing = new("Shop.sln", "Debug", "Build", DateTimeOffset.Now, TimeSpan.FromSeconds(10), "succeeded", true, TimeSpan.FromSeconds(1.5),
                [new("Shop.Tests", ide.TestsProject, TimeSpan.FromSeconds(8), 0.8, "built", 2, 0), new("Shop", ide.ShopProject, TimeSpan.FromSeconds(4.25), 0.425, "up_to_date", 0, 0)],
                [new("CoreCompile", TimeSpan.FromSeconds(5), 2, 0.5), new("ResolveAssemblyReferences", TimeSpan.FromSeconds(1.2346), 2, 0.12345), new("Copy", TimeSpan.FromSeconds(0.1), 9, 0.01)],
                [new("Csc", TimeSpan.FromSeconds(5), 2, 0.5)], 2, 0, ["CoreCompile took half of the build."], "Compared with the timed build of yesterday: 12 s then, 10 s now (2 s faster).", 3),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var report = await agent.CallAsync("build_timing");
        Assert.Equal(10, report.Num("seconds"));
        Assert.Equal(1.5, report.Num("restoreSeconds"));
        Assert.Equal(["Shop.Tests", "Shop"], report.Items("projects").Select(p => p.Str("name")));
        Assert.Equal(80, report.Items("projects").First().Num("percent"));
        Assert.Equal(2, report.Items("projects").First().GetProperty("warnings").GetInt32());
        Assert.Equal(1.235, report.Items("targets").ElementAt(1).Num("seconds"));
        Assert.Equal(12.3, report.Items("targets").ElementAt(1).Num("percent"));
        Assert.Single(report.Items("findings"));
        Assert.Contains("2 s faster", report.Str("comparison"));
        Assert.Equal(3, report.GetProperty("earlierRuns").GetInt32());

        var cut = await agent.CallAsync("build_timing", new { max = 1 });
        Assert.Equal(["CoreCompile"], cut.Items("targets").Select(t => t.Str("name")));
        Assert.True(cut.GetProperty("truncated").GetBoolean());

        analysis.Timing = analysis.Timing with { HasTimings = false, Outcome = "cancelled", Targets = [], Tasks = [] };
        Assert.Contains("no performance summary", (await agent.CallAsync("build_timing")).Str("note"));
        analysis.Timing = null;
        Assert.Contains("Build with timing report", await agent.FailAsync("build_timing"));
    }

    // ------------------------------------------------------------------ Project dependencies

    [Fact]
    public async Task ProjectDependenciesListTheGraphBothWays()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide)
        {
            Graph = [new("Shop.Tests", ide.TestsProject, [ide.ShopProject]), new("Shop", ide.ShopProject, [])],
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var graph = await agent.CallAsync("project_dependencies");
        var rows = graph.Items("projects").ToArray();
        Assert.Equal(["Shop", "Shop.Tests"], rows.Select(r => r.Str("name")));
        Assert.Equal(["Shop.Tests"], rows[0].Items("referencedBy").Select(r => r.GetString()));
        Assert.Equal(["Shop"], rows[1].Items("references").Select(r => r.GetString()));

        var one = await agent.CallAsync("project_dependencies", new { max = 1 });
        Assert.Single(one.Items("projects"));
        Assert.True(one.GetProperty("truncated").GetBoolean());

        Assert.Contains("package needs project", await agent.FailAsync("project_dependencies", new { package = "Newtonsoft.Json" }));
        Assert.Contains("No project", await agent.FailAsync("project_dependencies", new { project = "Nope" }));
    }

    [Fact]
    public async Task ProjectDependenciesOfOneProjectSayWhatIsUsedAndWhyAPackageIsThere()
    {
        using var ide = new FakeIde();
        var analysis = new FakeAnalysisHosts(ide)
        {
            Dependencies = new("Shop.Tests", ide.TestsProject, ["net10.0", "net48"],
                [new("Package", "xunit", "2.9.3", ["net10.0", "net48"], "used", null, null), new("Package", "Moq", "4.20.0", ["net10.0"], "appears_unused", null, null),
                 new("Project", "Shop", "1.0.0", ["net10.0", "net48"], "cannot_tell", "It adds analyzers.", ide.ShopProject)],
                ["Castle.Core 5.1.1", "xunit.core 2.9.3", "xunit.assert 2.9.3"], true, null, null,
                [new("net10.0", ["Moq 4.20.0", "Castle.Core 5.1.1"]), new("net48", ["Moq 4.20.0", "Castle.Core 5.1.1"])], false),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var found = await agent.CallAsync("project_dependencies", new { project = "Shop.Tests", package = "Castle.Core" });
        Assert.Equal($"dependencies {ide.TestsProject} check=True why=Castle.Core", analysis.Calls.Single());
        var references = found.Items("references").ToArray();
        Assert.Equal(["Moq", "xunit", "Shop"], references.Select(r => r.Str("name")));
        Assert.Equal("appears_unused", references[0].Str("verdict"));
        Assert.Equal(["net10.0"], references[0].Items("frameworks").Select(f => f.GetString()));
        Assert.False(references[1].TryGetProperty("frameworks", out _));
        Assert.Equal("It adds analyzers.", references[2].Str("reason"));
        Assert.Equal(["net10.0: Moq 4.20.0 → Castle.Core 5.1.1", "net48: Moq 4.20.0 → Castle.Core 5.1.1"], found.Items("why").Select(w => w.GetString()));
        Assert.Contains("reflection", found.Str("note"));
        Assert.Equal(3, found.GetProperty("broughtTotal").GetInt32());

        var bounded = await agent.CallAsync("project_dependencies", new { project = ide.TestsProject, checkUse = false, max = 2 });
        Assert.Equal($"dependencies {ide.TestsProject} check=False why=", analysis.Calls[^1]);
        Assert.Equal(2, bounded.Items("references").Count());
        Assert.Equal(2, bounded.Items("brought").Count());
        Assert.True(bounded.GetProperty("truncated").GetBoolean());

        analysis.Dependencies = analysis.Dependencies with { Why = [] };
        Assert.Contains("not in the project's restore graph", (await agent.CallAsync("project_dependencies", new { project = "Shop.Tests", package = "Nope" })).Str("note"));
    }

    // ------------------------------------------------------------------ Project properties

    [Fact]
    public async Task ProjectPropertiesAreReadByPageWithoutCredentials()
    {
        using var ide = new FakeIde();
        // Built from parts so that no credential-like literal is in the source: a URL with a user name and password before its host.
        string login = string.Concat("builder", ":", "hunter", "2");
        var analysis = new FakeAnalysisHosts(ide)
        {
            Properties = new("Shop", ide.ShopProject, true,
            [
                new("Application", "OutputType", "Output type", "WinExe", "project", null),
                new("Application", "StartupObject", "Startup object", null, "not_set", null),
                new("Build", "Nullable", "Nullable", "enable", "inherited", null),
                new("Build", "Optimize", "Optimize code", "true", "conditioned", "Set for Release only: edit the project file to change it."),
                new("Package", "RepositoryUrl", "Repository URL", $"https://{login}@example.com/shop.git", "project", null),
            ], ["Shop", "Shop (no debugger)"], null),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        var all = await agent.CallAsync("project_properties", new { project = "Shop" });
        Assert.Equal($"properties {ide.ShopProject}", analysis.Calls.Single());
        Assert.Equal("sdk", all.Str("format"));
        Assert.Equal(["OutputType", "Nullable", "Optimize", "RepositoryUrl"], all.Items("properties").Select(p => p.Str("name")));
        Assert.Equal("https://(redacted)@example.com/shop.git", all.Items("properties").Last().Str("value"));
        Assert.DoesNotContain(login, all.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(["Shop", "Shop (no debugger)"], all.Items("launchProfiles").Select(p => p.GetString()));

        var page = await agent.CallAsync("project_properties", new { project = "Shop", page = "application", includeNotSet = true });
        Assert.Equal(["OutputType", "StartupObject"], page.Items("properties").Select(p => p.Str("name")));
        Assert.Equal("not_set", page.Items("properties").Last().Str("source"));

        Assert.Contains("no page 'Debug'", await agent.FailAsync("project_properties", new { project = "Shop", page = "Debug" }));
        Assert.Contains("No project", await agent.FailAsync("project_properties", new { project = "Nope" }));
    }

    [Fact]
    public void CredentialsAreTakenOutOfEveryUrlInAValue()
    {
        string user = string.Concat("me", ":", "pw");
        Assert.Equal("git+https://(redacted)@host/a.git;ssh://(redacted)@other/b", ProjectInsightTools.WithoutCredentials($"git+https://{user}@host/a.git;ssh://{user}@other/b"));
        Assert.Equal("https://example.com/a@b", ProjectInsightTools.WithoutCredentials("https://example.com/a@b"));
        Assert.Equal("someone@example.com", ProjectInsightTools.WithoutCredentials("someone@example.com"));
        Assert.Null(ProjectInsightTools.WithoutCredentials(null));
    }

    // Every credential-like value below is joined from harmless parts at run time, so that the source holds no literal that looks like one.
    private static string Join(params string[] parts) => string.Concat(parts);

    [Fact]
    public void UrlUserInformationIsFoundByItsPlaceWhateverCharactersItHolds()
    {
        string hidden = Join("zq", "x;y");
        string odd = Join("zq", "%40!$&'()*+,=:", "@w");
        string Redact(string value) => ProjectInsightTools.WithoutCredentials(value)!;

        Assert.Equal("https://(redacted)@feed.example/v3/index.json", Redact(Join("https://", "me:", hidden, "@feed.example/v3/index.json")));
        Assert.Equal("https://(redacted)@feed.example", Redact(Join("https://", "me:", odd, "@feed.example")));
        Assert.Equal("git+https://(redacted)@host/a.git;ssh://(redacted)@other;https://plain.example/c", Redact(Join("git+https://me:", hidden, "@host/a.git;ssh://", hidden, "@other;https://plain.example/c")));
        Assert.Equal("Clone from https://(redacted)@host:8443/repo?ref=main then build.", Redact(Join("Clone from https://", hidden, "@host:8443/repo?ref=main then build.")));
        Assert.Equal("https://(redacted)@host#top", Redact(Join("https://", "zqtokenonly", "@host#top")));
        Assert.Equal("https://example.com/a@b", Redact("https://example.com/a@b"));
        // Without a path the authority runs on to the last @, so text after a bare address is hidden too: too much, never too little.
        Assert.Equal("https://(redacted)@example.com", Redact("https://example.com;someone@example.com"));
        Assert.Equal("someone@example.com", Redact("someone@example.com"));
        Assert.Null(ProjectInsightTools.WithoutCredentials(null));
    }

    [Fact]
    public void ConnectionStringSecretsNuGetPasswordsAndSecretOptionsAreRedacted()
    {
        string Redact(string value) => ProjectInsightTools.WithoutCredentials(value)!;
        string word = Join("zq", "pw");

        Assert.Equal("Server=db;Database=Shop;User ID=(redacted);Password=(redacted);Encrypt=true",
            Redact(Join("Server=db;Database=Shop;User ID=", "zqsa", ";Pass", "word=", word, ";Encrypt=true")));
        Assert.Equal("Data Source=db;Uid=(redacted);Pwd=(redacted)", Redact(Join("Data Source=db;Uid=", "zqsa", ";Pw", "d=\"", word, ";x\"")));
        Assert.Equal("DefaultEndpointsProtocol=https;AccountName=shop;AccountKey=(redacted);EndpointSuffix=core.windows.net",
            Redact(Join("DefaultEndpointsProtocol=https;AccountName=shop;Account", "Key=", word, "==;EndpointSuffix=core.windows.net")));
        Assert.Equal("ClearTextPassword=(redacted)", Redact(Join("ClearText", "Password=", word)));
        Assert.Equal("-p:Password=(redacted)", Redact(Join("-p:Pass", "word=", word, " -c Release")));
        Assert.Equal("--password (redacted) --token (redacted) -v", Redact(Join("--pass", "word ", word, " --to", "ken \"", word, " x\" -v")));
        // A key=value pair runs to the next semicolon, as a connection string's does, so the rest of a command line goes with it.
        Assert.Equal("--api-key=(redacted)", Redact(Join("--api", "-key=", word, " -v")));
        Assert.Equal("--verbose -o out", Redact("--verbose -o out"));
    }

    [Fact]
    public async Task ProjectPropertiesNeverReturnACredentialWhereverTheValueHoldsIt()
    {
        using var ide = new FakeIde();
        string secret = Join("zq", "se;cr@et");
        var analysis = new FakeAnalysisHosts(ide)
        {
            Properties = new("Shop", ide.ShopProject, true,
            [
                new("Package", "RepositoryUrl", "Repository URL", Join("git+https://me:", secret, "@example.com/shop.git"), "project", null),
                new("Build", "RestoreSources", "Restore sources", Join("https://api.nuget.org/v3/index.json;https://bot:", secret, "@feed.example/index.json"), "project", null),
                new("Build", "ConnectionString", "Connection string", Join("Server=db;Pass", "word=", secret.Replace(";", ""), ";Encrypt=true"), "inherited", Join("Set in Directory.Build.props as https://", secret, "@host/x")),
                new("Build", "StartArguments", "Start arguments", Join("--api", "-key ", secret.Replace(";", "")), "project", null),
            ], [], null),
        };
        await using var test = await McpTestServer.StartAsync(Providers(ide, analysis, new FakeWorkspaceHosts(ide)));
        var agent = await test.ConnectAsync();

        string raw = (await agent.CallAsync("project_properties", new { project = "Shop" })).GetRawText();
        Assert.DoesNotContain("zq", raw, StringComparison.Ordinal);
        Assert.Contains("https://api.nuget.org/v3/index.json;https://(redacted)@feed.example/index.json", raw, StringComparison.Ordinal);
    }

    /// <summary>Stands for a host whose tools are listed but never called.</summary>
    public class Unused : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException(targetMethod?.Name + " is not used here.");
    }
}

/// <summary>The hosts behind the affected tests, code insight and project insight tools, answering with what a test put in and noting what they were asked.</summary>
internal sealed class FakeAnalysisHosts(FakeIde ide) : ITestImpactHost, ICodeInsightHost, IProjectInsightHost
{
    public List<string> Calls { get; } = [];
    public string? Error { get; set; }
    public StudioAffectedTests Affected { get; set; } = new(StudioAffectedBaseline.LastTestRun, [], [], 0, true, null);
    public TypeHierarchyResult Hierarchy { get; set; } = new("", null, []);
    public CallHierarchyResult Callers { get; set; } = new("", null, []);
    public StudioCodeMetrics Metrics { get; set; } = new([], 0, 0, []);
    public StudioBuildTiming? Timing { get; set; }
    public IReadOnlyList<StudioProjectNode> Graph { get; set; } = [];
    public StudioProjectDependencies? Dependencies { get; set; }
    public StudioProjectProperties? Properties { get; set; }

    private Task<T> Answer<T>(string call, T value)
    {
        lock (Calls) Calls.Add(call);
        return Error is { } error ? Task.FromException<T>(new InvalidOperationException(error)) : Task.FromResult(value);
    }

    public Task<StudioAffectedTests> GetAffectedTestsAsync(StudioAffectedBaseline? baseline, CancellationToken cancellationToken) => Answer("affected " + (baseline?.ToString() ?? "pane"), Affected);
    public Task<TypeHierarchyResult> GetTypeHierarchyAsync(CodePosition position, CancellationToken cancellationToken) => Answer($"hierarchy {position.Path}:{position.Line}:{position.Column}", Hierarchy);
    public Task<CallHierarchyResult> FindCallersAsync(CodePosition position, CancellationToken cancellationToken) => Answer($"callers {position.Path}:{position.Line}:{position.Column}", Callers);
    public Task<StudioCodeMetrics> GetCodeMetricsAsync(string? projectPath, string? filePath, bool hotspots, CancellationToken cancellationToken) =>
        Answer($"metrics {projectPath ?? "*"} {filePath ?? "*"} hotspots={hotspots}", Metrics);
    public Task<StudioBuildTiming?> GetBuildTimingAsync(CancellationToken cancellationToken) => Answer("timing", Timing);
    public Task<IReadOnlyList<StudioProjectNode>> GetProjectGraphAsync(CancellationToken cancellationToken) => Answer("graph", Graph);
    public Task<StudioProjectDependencies> GetProjectDependenciesAsync(string projectPath, bool check, string? why, CancellationToken cancellationToken) =>
        Answer($"dependencies {projectPath} check={check} why={why}", Dependencies ?? new(Path.GetFileNameWithoutExtension(projectPath), projectPath, [], [], [], false, null, null));
    public Task<StudioProjectProperties> GetProjectPropertiesAsync(string projectPath, CancellationToken cancellationToken) =>
        Answer($"properties {projectPath}", Properties ?? new(Path.GetFileNameWithoutExtension(projectPath), projectPath, true, [], [], null));

    public override string ToString() => ide.Folder;
}
