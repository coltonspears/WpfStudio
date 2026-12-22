using ModelContextProtocol;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The tools for building, testing, code, the editor and the debugger as an agent meets them: a real server over HTTP and
/// an IDE that answers with what each test put in.
/// </summary>
public sealed class McpIdeToolsTests
{
    [Fact]
    public async Task BuildingAndTestingAreOfferedOnlyWhenTheUserAllowedThem()
    {
        // Options made before the level existed have it off.
        Assert.False(new StudioMcpOptions { Token = "t", TraceDirectory = "d" }.AllowBuild);
        Assert.False(new StudioMcpOptions { Token = "t", TraceDirectory = "d", AllowBuild = true, AllowControl = false }.Allows(McpAccess.Build));
        using var ide = new FakeIde();
        await using (var standard = await McpTestServer.StartAsync(ide.Providers()))
        {
            var agent = await standard.ConnectAsync();
            var names = (await agent.ListToolsAsync()).Select(t => t.Name).ToHashSet();
            Assert.Superset(new HashSet<string> { "build_status", "build_cancel", "problems_list", "code_diagnostics", "tests_list", "tests_results", "tests_cancel", "code_rename", "editor_save_all", "debug_set_breakpoint", "debug_evaluate" }, names);
            Assert.DoesNotContain("build_run", names);
            Assert.DoesNotContain("tests_run", names);
            Assert.DoesNotContain("debug_start", names);
            Assert.IsType<McpProtocolException>(await Record.ExceptionAsync(async () => await agent.CallToolAsync("build_run")));
            // What the model reads says how the user turns it on.
            Assert.Contains("Settings > Agents >", (await agent.CallAsync("build_status")).Str("note"));
            Assert.Contains("Settings > Agents", agent.ServerInstructions);
            Assert.DoesNotContain(ide.Calls, c => c.StartsWith("build ", StringComparison.Ordinal));
        }
        await using (var readOnly = await McpTestServer.StartAsync(ide.Providers(), allowControl: false, allowBuild: true))
        {
            var tools = await (await readOnly.ConnectAsync()).ListToolsAsync();
            Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations!.ReadOnlyHint, t.Name));
            Assert.DoesNotContain(tools, t => t.Name is "build_run" or "tests_run" or "code_rename");
        }
        await using var building = await McpTestServer.StartAsync(ide.Providers(), allowBuild: true);
        var names2 = (await (await building.ConnectAsync()).ListToolsAsync()).Select(t => t.Name).ToArray();
        Assert.Contains("build_run", names2);
        Assert.Contains("tests_run", names2);
        Assert.DoesNotContain("debug_start", names2);
    }

    [Fact]
    public async Task ABuildReturnsItsErrorsFirstAndCanBeCancelled()
    {
        using var ide = new FakeIde();
        ide.Build = async (call, progress, token) =>
        {
            progress.Report(new("Restoring Shop"));
            // A notification sent just before the answer can arrive after it, and the client drops it then.
            await Task.Delay(1200, token);
            IReadOnlyList<Contracts.WorkspaceDiagnostic> found = [
                FakeIde.Problem("Warning", "CS0168", "unused", ide.Cart, 3, 5, ide.ShopProject),
                FakeIde.Problem("Error", "CS0103", "The name 'x' does not exist", ide.Cart, 4, 9, ide.ShopProject),
                FakeIde.Problem("Warning", "NU1603", "package version", null, 0, 0, ide.ShopProject),
            ];
            return new BuildReport(call.Action, call.ProjectPath ?? "Shop.sln", call.Configuration ?? "Debug", false, false, 1, TimeSpan.FromSeconds(3.21), DateTimeOffset.Now, found);
        };
        await using var test = await McpTestServer.StartAsync(ide.Providers(), allowBuild: true);
        var agent = await test.ConnectAsync();

        var reports = new Reports();
        var outcome = await agent.CallAsync("build_run", new { project = "shop", operation = "rebuild", configuration = "release", maxDiagnostics = 2 }, reports);
        Assert.Contains($"build Rebuild {ide.ShopProject} Release", ide.Calls);
        Assert.False(outcome.GetProperty("succeeded").GetBoolean());
        Assert.Equal(1, outcome.GetProperty("errors").GetInt32());
        Assert.Equal(2, outcome.GetProperty("warnings").GetInt32());
        var rows = outcome.Items("diagnostics").ToArray();
        Assert.Equal(["error", "warning"], rows.Select(r => r.Str("severity")));
        Assert.Equal(4, rows[0].GetProperty("line").GetInt32());
        Assert.True(outcome.GetProperty("truncated").GetBoolean());
        Assert.Contains("problems_list", outcome.Str("note"));
        await reports.FirstAsync(r => r.Message!.Contains("Restoring Shop", StringComparison.Ordinal));

        Assert.Contains("Debug, Release", await agent.FailAsync("build_run", new { configuration = "Fast" }));
        Assert.Contains("Shop, Shop.Tests", await agent.FailAsync("build_run", new { project = "Nope" }));

        // Cancelling the call cancels the build in the IDE.
        var cancelled = new TaskCompletionSource();
        ide.Build = async (_, _, token) =>
        {
            await using (token.Register(cancelled.SetResult)) await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("unreachable");
        };
        using var stop = new CancellationTokenSource();
        var call = agent.CallToolAsync("build_run", cancellationToken: stop.Token).AsTask();
        await Task.Delay(300);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The IDE's refusal reaches the model as it is.
        ide.Build = (_, _, _) => throw new InvalidOperationException("WpfStudio is running a test run. Wait for it to end, or call build_cancel.");
        Assert.Contains("build_cancel", await agent.FailAsync("build_run"));
    }

    [Fact]
    public async Task ProblemsAreFilteredPagedAndSayHowFreshTheyAre()
    {
        using var ide = new FakeIde();
        ide.Problems = new([
            new(FakeIde.Problem("Warning", "CS0168", "unused variable", ide.Cart, 3, 5, ide.ShopProject), ProblemOrigin.Live),
            new(FakeIde.Problem("Error", "CS0103", "The name 'x' does not exist", ide.Cart, 4, 9, ide.ShopProject), ProblemOrigin.Live),
            new(FakeIde.Problem("Error", "XAML0010", "Binding path 'Totl' not found", ide.View, 2, 1, ide.ShopProject), ProblemOrigin.Xaml),
            new(FakeIde.Problem("Error", "MSB3027", "Could not copy", null, 0, 0, ide.TestsProject), ProblemOrigin.Build),
        ], false, "Checking 2 projects for errors…", DateTimeOffset.Now);
        await using var test = await McpTestServer.StartAsync(ide.Providers());
        var agent = await test.ConnectAsync();

        var all = await agent.CallAsync("problems_list", new { limit = 2, waitForAnalysisMs = 250 });
        Assert.Contains("problems wait 250", ide.Calls);
        Assert.Equal(4, all.GetProperty("total").GetInt32());
        Assert.Equal(3, all.GetProperty("errors").GetInt32());
        Assert.Equal(2, all.GetProperty("nextOffset").GetInt32());
        Assert.False(all.GetProperty("analysisComplete").GetBoolean());
        Assert.Contains("Checking 2 projects", all.Str("note"));
        Assert.All(all.Items("problems"), row => Assert.Equal("error", row.Str("severity")));
        // A build row has no place, and says so by leaving it out rather than with line 0.
        var build = (await agent.CallAsync("problems_list", new { origin = "build" })).Items("problems").Single();
        Assert.False(build.TryGetProperty("line", out _));
        Assert.Equal("Shop.Tests", build.Str("project"));

        var inFolder = await agent.CallAsync("problems_list", new { file = "src/Shop", severity = "error" });
        Assert.Equal(2, inFolder.GetProperty("total").GetInt32());
        Assert.Equal(["CS0103", "XAML0010"], inFolder.Items("problems").Select(r => r.Str("code")).Order());
        Assert.Equal("xaml", (await agent.CallAsync("problems_list", new { code = "xaml0010" })).Items("problems").Single().Str("origin"));
        ide.Problems = ide.Problems with { AnalysisComplete = true };
        Assert.Contains("Nothing matches", (await agent.CallAsync("problems_list", new { text = "nothing like this" })).Str("note"));

        // Paths outside the solution's folder are refused, whichever way they are written.
        Assert.Contains("outside the folder", await agent.FailAsync("problems_list", new { file = "../elsewhere" }));
        Assert.Contains("outside the folder", await agent.FailAsync("code_diagnostics", new { path = Path.GetTempPath() + "other.cs" }));
        Assert.Contains("neither", await agent.FailAsync("code_diagnostics", new { path = "notes.txt" }));
        Assert.Contains("between 0 and 60000", await agent.FailAsync("problems_list", new { waitForAnalysisMs = 70000 }));

        ide.FileDiagnostics = new([FakeIde.Problem("Info", "IDE0090", "Simplify new", ide.Cart, 2, 1), FakeIde.Problem("Error", "CS1002", "; expected", ide.Cart, 4, 20)], true, true, null);
        var file = await agent.CallAsync("code_diagnostics", new { path = "src/Shop/Cart.cs" });
        Assert.Contains("analyze " + ide.Cart, ide.Calls);
        Assert.Equal(ide.Cart, file.Str("path"));
        Assert.Equal("editor", file.Str("source"));
        Assert.True(file.GetProperty("unsavedEdits").GetBoolean());
        Assert.Equal(["CS1002", "IDE0090"], file.Items("problems").Select(r => r.Str("code")));

        ide.Workspace = ide.Workspace with { Path = null, Projects = [] };
        Assert.Contains("No solution or folder is open", await agent.FailAsync("code_diagnostics", new { path = ide.Cart }));
    }

    [Fact]
    public async Task TestsAreChosenByNameRunWithProgressAndTheirFailuresRead()
    {
        using var ide = new FakeIde();
        await using var test = await McpTestServer.StartAsync(ide.Providers(), allowBuild: true);
        var agent = await test.ConnectAsync();

        var list = await agent.CallAsync("tests_list", new { className = "OrderTests.Nested" });
        Assert.Equal("Ships", list.Items("tests").Single().Str("method"));
        Assert.Equal(1, (await agent.CallAsync("tests_list", new { outcome = "failed" })).GetProperty("total").GetInt32());
        Assert.Equal(2, (await agent.CallAsync("tests_list", new { text = "adds", limit = 1 })).GetProperty("total").GetInt32());

        var reports = new Reports();
        ide.Run = async (choices, failedOnly, progress, token) =>
        {
            progress.Report(new("Running the tests of Shop.Tests…", 1, 2));
            await Task.Delay(1500, token);
            return new(true, "1 of 2 tests failed", TimeSpan.FromSeconds(1.5), [.. ide.Tests.Tests.Take(2)], []);
        };
        var run = await agent.CallAsync("tests_run", new { classes = new[] { "CartTests" }, methods = new[] { "OrderTests.Adds" } }, reports);
        Assert.Contains("tests run Shop.Tests:Shop.Tests.CartTests:* | Shop.Tests:Shop.Tests.OrderTests:Adds", ide.Calls);
        Assert.True(run.GetProperty("completed").GetBoolean());
        Assert.Equal(1, run.GetProperty("failed").GetInt32());
        var failure = run.Items("failures").Single();
        Assert.Equal("Removes", failure.Str("method"));
        Assert.Contains("22 more lines", failure.Str("stack"));
        Assert.Contains("(1 of 2)", (await reports.FirstAsync(r => r.Message!.Contains("Shop.Tests", StringComparison.Ordinal))).Message);

        Assert.Contains("tests_list", await agent.FailAsync("tests_run", new { methods = new[] { "CartTests.Missing" } }));
        Assert.Contains("failedOnly", await agent.FailAsync("tests_run", new { classes = new[] { "OrderTests" }, failedOnly = true }));
        Assert.Contains("Shop.Tests", await agent.FailAsync("tests_run", new { projects = new[] { "Shop" } }));

        // One test in full: message, stack trace and output.
        var one = (await agent.CallAsync("tests_results", new { test = "CartTests.Removes" })).Items("results").Single();
        Assert.Contains("Expected: 1", one.Str("message"));
        Assert.Equal(30, one.Str("stack").Split('\n').Length);
        var page = await agent.CallAsync("tests_results", new { limit = 1 });
        Assert.Equal("failed", page.Items("results").Single().Str("outcome"));
        Assert.Equal(1, page.GetProperty("nextOffset").GetInt32());

        // A run that outlives the call is not cancelled with it.
        var started = new TaskCompletionSource<CancellationToken>();
        ide.Run = async (_, _, _, token) =>
        {
            started.SetResult(token);
            await Task.Delay(5000, CancellationToken.None);
            return new(true, "", TimeSpan.Zero, [], []);
        };
        var background = await agent.CallAsync("tests_run", new { wait = false });
        Assert.False(background.GetProperty("completed").GetBoolean());
        Assert.False((await started.Task).CanBeCanceled);
    }

    [Fact]
    public async Task TestsRunAgainAndAgainSayHowOftenEachPassed()
    {
        using var ide = new FakeIde();
        await using var test = await McpTestServer.StartAsync(ide.Providers(), allowBuild: true);
        var agent = await test.ConnectAsync();

        var run = await agent.CallAsync("tests_run", new { classes = new[] { "CartTests" }, repeat = 10, stopOnFailure = false });

        Assert.Contains("tests repeat 10 Shop.Tests:Shop.Tests.CartTests:*", ide.Calls);
        Assert.Equal(10, run.GetProperty("runs").GetInt32());
        Assert.Equal(3, run.GetProperty("failedRun").GetInt32());
        // The one that did not pass every time comes first, with its first failure.
        var flaky = run.Items("passCounts").First();
        Assert.Equal(("Removes", 7, 10, 3), (flaky.Str("method"), flaky.GetProperty("passed").GetInt32(), flaky.GetProperty("runs").GetInt32(), flaky.GetProperty("firstFailedRun").GetInt32()));
        Assert.Contains("Expected: 1", flaky.Str("firstFailure"));
        Assert.Equal(3, run.Items("passCounts").Count());

        // Once is an ordinary run, without pass counts; until failure is what repeat does unless told otherwise.
        var once = await agent.CallAsync("tests_run", new { classes = new[] { "CartTests" } });
        Assert.False(once.TryGetProperty("passCounts", out _));
        Assert.Contains("tests run Shop.Tests:Shop.Tests.CartTests:*", ide.Calls);
        await agent.CallAsync("tests_run", new { methods = new[] { "CartTests.Removes" }, repeat = 25 });
        Assert.Contains("tests repeat 25 until failure Shop.Tests:Shop.Tests.CartTests:Removes", ide.Calls);

        Assert.Contains("repeat is from 1 to 100", await agent.FailAsync("tests_run", new { repeat = 101 }));
        Assert.Contains("repeat is from 1 to 100", await agent.FailAsync("tests_run", new { repeat = 0 }));
    }

    [Fact]
    public async Task ASymbolIsNamedOrPlacedAndARenameIsPlannedBeforeItIsMade()
    {
        using var ide = new FakeIde();
        string other = ide.Write("src/Shop/Legacy/Cart.cs", "namespace Shop.Legacy; public class Cart { }");
        ide.Symbol("Cart", "Class", "Shop", ide.Cart, 2, 14);
        ide.Symbol("Cart", "Class", "Shop.Legacy", other, 1, 37);
        ide.Symbol("Total", "Method", "Shop.Cart", ide.Cart, 4, 16);
        await using var test = await McpTestServer.StartAsync(ide.Providers());
        var agent = await test.ConnectAsync();

        string ambiguous = await agent.FailAsync("code_references", new { symbol = "Cart" });
        Assert.Contains("2 declarations", ambiguous);
        Assert.Contains(other + ":1", ambiguous);
        ide.References = new([new(ide.Cart, 40, 4, 4, 3, "Cart", LineText: "    var c = new Cart();"), new(ide.View, 10, 4, 2, 7, "Cart"), new(ide.Cart, 20, 4, 2, 14, "Cart", LineText: "public class Cart")], []);
        var references = await agent.CallAsync("code_references", new { symbol = "Legacy.Cart", limit = 2 });
        Assert.Contains($"references {other}:1:37", ide.Calls);
        Assert.Equal(3, references.GetProperty("total").GetInt32());
        Assert.Equal(2, references.GetProperty("files").GetInt32());
        Assert.Equal(2, references.GetProperty("nextOffset").GetInt32());
        Assert.Equal([2, 4], references.Items("byFile").Single().Items("references").Select(r => r.GetProperty("line").GetInt32()));
        await agent.CallAsync("code_definition", new { path = "src/Shop/Cart.cs", line = 4, column = 16 });
        Assert.Contains($"definition {ide.Cart}:4:16", ide.Calls);
        Assert.Contains("1-based", await agent.FailAsync("code_definition", new { path = "src/Shop/Cart.cs", line = 0, column = 1 }));
        Assert.Contains("Say which symbol", await agent.FailAsync("code_symbol_info", new { path = "src/Shop/Cart.cs" }));
        Assert.Contains("Nothing declared", await agent.FailAsync("code_implementations", new { symbol = "Missing" }));

        ide.Rename = new([new(ide.Cart, 3, Saved: true), new(ide.View, 1, Saved: false)], ["Shop.Tests uses it through reflection"], false);
        var plan = await agent.CallAsync("code_rename", new { symbol = "Total", newName = "Sum" });
        Assert.False(plan.GetProperty("applied").GetBoolean());
        Assert.Equal(4, plan.GetProperty("edits").GetInt32());
        Assert.False(plan.Items("changes").First().TryGetProperty("saved", out _));
        Assert.Contains("apply", plan.Str("note"));
        var made = await agent.CallAsync("code_rename", new { symbol = "Total", newName = "Sum", apply = true });
        Assert.Contains($"rename {ide.Cart}:4:16 to Sum apply", ide.Calls);
        Assert.Contains(DocumentSaving.Setting, made.Str("note"));
        Assert.Contains("not a name", await agent.FailAsync("code_rename", new { symbol = "Total", newName = "two words" }));
    }

    [Fact]
    public async Task TheEditorsUnsavedTextIsReadAndBounded()
    {
        using var ide = new FakeIde();
        ide.Editor = new([new(ide.Cart, true, false), new(ide.View, false, true)], ide.Cart, 4, 9, new(4, 5, 4, 10, "Total"));
        ide.Open[ide.Cart] = new("namespace Shop;\npublic class Cart\n{\n    public int Total() => 42;\n}\n", true);
        await using var test = await McpTestServer.StartAsync(ide.Providers());
        var agent = await test.ConnectAsync();

        var state = await agent.CallAsync("editor_state");
        Assert.Equal(1, state.GetProperty("dirtyCount").GetInt32());
        Assert.Equal("Total", state.GetProperty("selection").Str("text"));
        Assert.True(state.Items("documents").Last().GetProperty("changedOnDisk").GetBoolean());

        var open = await agent.CallAsync("editor_read", new { path = "src/Shop/Cart.cs", startLine = 4, endLine = 4 });
        Assert.Equal("editor", open.Str("source"));
        Assert.Equal("    public int Total() => 42;", open.Str("text"));
        var disk = await agent.CallAsync("editor_read", new { path = "notes.txt", startLine = 2 });
        Assert.Equal("disk", disk.Str("source"));
        Assert.Equal("two\nthree\nfour\nfive", disk.Str("text"));
        Assert.Equal(5, disk.GetProperty("totalLines").GetInt32());
        ide.Write("big.txt", string.Join('\n', Enumerable.Range(1, 2500)));
        var cut = await agent.CallAsync("editor_read", new { path = "big.txt" });
        Assert.Equal(2001, cut.GetProperty("nextStartLine").GetInt32());
        Assert.Contains("past its end", await agent.FailAsync("editor_read", new { path = "notes.txt", startLine = 9 }));
        Assert.Contains("outside the folder", await agent.FailAsync("editor_read", new { path = "/etc/hostname" }));

        ide.Saved = new([ide.Cart], [ide.View]);
        await using var saving = await McpTestServer.StartAsync(ide.Providers(), allowSave: true);
        var saved = await (await saving.ConnectAsync()).CallAsync("editor_save_all");
        Assert.Equal(1, saved.GetProperty("savedCount").GetInt32());
        Assert.Contains("still hold unsaved edits", saved.Str("note"));
    }

    [Fact]
    public async Task TheDebuggerIsDrivenThroughTheIde()
    {
        using var ide = new FakeIde();
        await using var test = await McpTestServer.StartAsync(ide.Providers(), allowLaunch: true);
        var agent = await test.ConnectAsync();

        Assert.Contains("debug_start", (await agent.CallAsync("debug_state")).Str("note"));
        var set = await agent.CallAsync("debug_set_breakpoint", new { path = "src/Shop/Cart.cs", line = 4, condition = "x > 1", hitCount = ">=2" });
        Assert.False(set.GetProperty("alreadyThere").GetBoolean());
        Assert.Equal("Pending", set.GetProperty("breakpoint").Str("status"));
        Assert.Equal(5, set.GetProperty("breakpoint").GetProperty("boundLine").GetInt32());
        Assert.Contains("not understood", await agent.FailAsync("debug_set_breakpoint", new { path = "src/Shop/Cart.cs", line = 4, hitCount = "often" }));
        Assert.Contains("C# files", await agent.FailAsync("debug_set_breakpoint", new { path = "src/Shop/CartView.xaml", line = 1 }));
        Assert.Equal(1, (await agent.CallAsync("debug_breakpoints", new { file = "src/Shop/Cart.cs" })).GetProperty("total").GetInt32());

        ide.DebugNext = new(DebugRunState.Stopped, "Paused · breakpoint", "breakpoint", Frames: [new(0, "Shop.Cart.Total()", ide.Cart, 4), new(1, "Program.Main()", null, 0)],
            Locals: [new("cart", "{Shop.Cart}", "Shop.Cart", 7), new("count", "3", "int", 0)]);
        ide.Members[7] = [new("Items", "Count = 2", "List<Item>", 8)];
        var stopped = await agent.CallAsync("debug_start", new { waitMs = 100 });
        Assert.Contains("debug wait 100", ide.Calls);
        Assert.Equal("stopped", stopped.Str("state"));
        Assert.Equal(7, stopped.Items("locals").First().GetProperty("reference").GetInt32());
        Assert.False(stopped.Items("frames").Last().TryGetProperty("line", out _));
        Assert.Equal("Items", (await agent.CallAsync("debug_variables", new { reference = 7 })).Items("variables").Single().Str("name"));
        Assert.Contains("no longer valid", await agent.FailAsync("debug_variables", new { reference = 99 }));
        var value = await agent.CallAsync("debug_evaluate", new { expression = "cart", frame = 1 });
        Assert.Contains("evaluate cart in frame 1", ide.Calls);
        Assert.Equal(7, value.GetProperty("reference").GetInt32());
        Assert.Contains("no frame 5", await agent.FailAsync("debug_state", new { frame = 5 }));
        Assert.Contains("is ended", (await agent.CallAsync("debug_stop")).Str("message"));
        Assert.Contains("Nothing was being debugged", (await agent.CallAsync("debug_stop")).Str("message"));
    }

    [Fact]
    public async Task NoToolWritesTheUsersUnsavedTextUnlessTheyAllowedIt()
    {
        Assert.False(new StudioMcpOptions { Token = "t", TraceDirectory = "d" }.AllowSaveDocuments);
        DocumentSaving.Require(false, "build_run", []);
        using var ide = new FakeIde();
        ide.Unsaved.Add(ide.Cart);
        ide.Tests = new([ide.Test("Shop.Tests.CartTests", "Adds", StudioTestOutcome.Passed)], false, "");
        await using (var test = await McpTestServer.StartAsync(ide.Providers(), allowBuild: true, allowLaunch: true))
        {
            var agent = await test.ConnectAsync();
            foreach (var (tool, arguments) in new (string, object?)[] { ("build_run", null), ("tests_run", null), ("debug_start", new { waitMs = 0 }) })
            {
                string refused = await agent.FailAsync(tool, arguments);
                Assert.Contains(ide.Cart, refused);
                Assert.Contains(DocumentSaving.Setting, refused);
                Assert.Contains("nothing was done", refused);
            }
            string saveAll = await agent.FailAsync("editor_save_all");
            Assert.Contains(DocumentSaving.Setting, saveAll);
            Assert.DoesNotContain("save all", ide.Calls);

            var formatted = await agent.CallAsync("code_format", new { path = "src/Shop/Cart.cs" });
            Assert.Contains("format " + ide.Cart, ide.Calls);
            Assert.False(formatted.GetProperty("saved").GetBoolean());
            Assert.Contains(DocumentSaving.Setting, formatted.Str("message"));
            ide.Format = new(false, false, "the language service is not running.");
            Assert.Contains("was not formatted: the language service is not running", await agent.FailAsync("code_format", new { path = "src/Shop/Cart.cs" }));
            ide.Format = new(true, true);
        }

        await using var allowed = await McpTestServer.StartAsync(ide.Providers(), allowBuild: true, allowSave: true);
        var trusted = await allowed.ConnectAsync();
        Assert.True((await trusted.CallAsync("build_run")).GetProperty("succeeded").GetBoolean());
        Assert.True((await trusted.CallAsync("code_format", new { path = "src/Shop/Cart.cs" })).GetProperty("saved").GetBoolean());
        Assert.Contains("format " + ide.Cart + " save", ide.Calls);
    }

    [Fact]
    public async Task ARenameListsEveryFileWithWhatHappenedToIt()
    {
        using var ide = new FakeIde();
        ide.Symbol("Total", "Method", "Shop.Cart", ide.Cart, 4, 16);
        string third = ide.Write("src/Shop/Checkout.cs", "namespace Shop; class Checkout { }");
        ide.Rename = new([new(ide.Cart, 3, Saved: true), new(ide.View, 1, Saved: false, SaveError: "The file changed on disk."), new(third, 2, Saved: true)], [], false);
        await using var test = await McpTestServer.StartAsync(ide.Providers(), allowSave: true);
        var made = await (await test.ConnectAsync()).CallAsync("code_rename", new { symbol = "Total", newName = "Sum", apply = true });
        Assert.Contains($"rename {ide.Cart}:4:16 to Sum apply save", ide.Calls);
        Assert.True(made.GetProperty("applied").GetBoolean());
        var changes = made.Items("changes").ToArray();
        Assert.Equal(3, changes.Length);
        var failed = Assert.Single(changes, c => c.TryGetProperty("saveError", out _));
        Assert.Equal(ide.View, failed.Str("path"));
        Assert.False(failed.GetProperty("saved").GetBoolean());
        Assert.Equal(2, changes.Count(c => c.GetProperty("saved").GetBoolean()));
        Assert.Contains("could not be saved", made.Str("note"));
    }

    [Fact]
    public async Task TheUsersBreakpointsAreChangedOnlyAsAskedAndNeverRemovedUnasked()
    {
        var users = new StudioBreakpoint("Cart.cs", 10, false, "Pending", "total > 1000", ">=3", "Total is {total}", 11, 2);
        Assert.Equal(users, new BreakpointChange("Cart.cs", 10).AppliedTo(users));
        Assert.Equal(users with { Condition = "" }, new BreakpointChange("Cart.cs", 10, Condition: "").AppliedTo(users));
        Assert.Equal(new StudioBreakpoint("Cart.cs", 12, true, "", "", "", ""), new BreakpointChange("Cart.cs", 12).AppliedTo(null));

        using var ide = new FakeIde();
        ide.Breakpoints.Add(users with { Path = ide.Cart });
        await using var test = await McpTestServer.StartAsync(ide.Providers());
        var agent = await test.ConnectAsync();

        var again = await agent.CallAsync("debug_set_breakpoint", new { path = "src/Shop/Cart.cs", line = 10 });
        Assert.True(again.GetProperty("alreadyThere").GetBoolean());
        Assert.Contains("set by the user", again.Str("note"));
        var kept = Assert.Single(ide.Breakpoints);
        Assert.Equal(("total > 1000", ">=3", "Total is {total}", false), (kept.Condition, kept.HitCount, kept.LogMessage, kept.Enabled));
        await agent.CallAsync("debug_set_breakpoint", new { path = "src/Shop/Cart.cs", line = 10, condition = "" });
        Assert.Equal(("", ">=3", "Total is {total}", false), (ide.Breakpoints[0].Condition, ide.Breakpoints[0].HitCount, ide.Breakpoints[0].LogMessage, ide.Breakpoints[0].Enabled));

        Assert.Contains("left in place", await agent.FailAsync("debug_remove_breakpoint", new { path = "src/Shop/Cart.cs", line = 10 }));
        Assert.Single(ide.Breakpoints);
        Assert.False((await agent.CallAsync("debug_set_breakpoint", new { path = "src/Shop/Cart.cs", line = 4 })).GetProperty("alreadyThere").GetBoolean());
        Assert.Contains("is removed", (await agent.CallAsync("debug_remove_breakpoint", new { path = "src/Shop/Cart.cs", line = 4 })).Str("message"));
        Assert.Contains("is removed", (await agent.CallAsync("debug_remove_breakpoint", new { path = "src/Shop/Cart.cs", line = 10, force = true })).Str("message"));
        Assert.Empty(ide.Breakpoints);
    }

    [Fact]
    public async Task StoppingAnAttachedProcessDetachesFromIt()
    {
        using var ide = new FakeIde { Attached = true };
        ide.Debug = new(DebugRunState.Running, "Running");
        await using var test = await McpTestServer.StartAsync(ide.Providers());
        Assert.Contains("keeps running", (await (await test.ConnectAsync()).CallAsync("debug_stop")).Str("message"));
    }

    [Fact]
    public async Task ALinkInsideTheSolutionCannotLeadOutOfIt()
    {
        using var ide = new FakeIde();
        string outside = Directory.CreateTempSubdirectory("wpfstudio-outside-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "not the solution's");
            LinkFolder(Path.Combine(ide.Folder, "linked"), outside);
            bool fileLinked = TryLinkFile(Path.Combine(ide.Folder, "secret.txt"), Path.Combine(outside, "secret.txt"));
            LinkFolder(Path.Combine(ide.Folder, "inside"), Path.Combine(ide.Folder, "src"));
            await using var test = await McpTestServer.StartAsync(ide.Providers());
            var agent = await test.ConnectAsync();
            Assert.Contains("is a link that leads to", await agent.FailAsync("editor_read", new { path = "linked/secret.txt" }));
            if (fileLinked) Assert.Contains("is a link that leads to", await agent.FailAsync("editor_read", new { path = "secret.txt" }));
            Assert.Equal("disk", (await agent.CallAsync("editor_read", new { path = "inside/Shop/Cart.cs" })).Str("source"));
        }
        finally
        {
            Directory.Delete(outside, true);
        }
    }

    /// <summary>
    /// A folder link. Windows lets only an elevated process, or any process in Developer Mode, make a symbolic link, but lets
    /// everyone make a junction, which is also the link an ordinary user is most likely to have in a solution folder.
    /// </summary>
    private static void LinkFolder(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            string said = made.StandardError.ReadToEnd() + made.StandardOutput.ReadToEnd();
            made.WaitForExit();
            Assert.True(made.ExitCode == 0, said);
        }
    }

    /// <summary>A file link, where this process may make one: Windows has no junction for files. False where it may not.</summary>
    private static bool TryLinkFile(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
