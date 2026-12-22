using ModelContextProtocol;
using WpfStudio.Hosting.Profiling;
using WpfStudio.Mcp.Tools;
using WpfStudio.Profiling.Tests.Tracing;

namespace WpfStudio.Mcp.Tests;

/// <summary>
/// The tracing tools as an agent meets them: an MCP client over HTTP, the application's profiler client, the real
/// profiling worker, and a recorded process whose work has a known shape.
/// </summary>
public sealed class McpTracingToolsTests
{
    private static string WorkerPath => Path.Combine(TraceWorkloadProcess.Root, "src", "WpfStudio.ProfilingHost", "bin", TraceWorkloadProcess.Configuration, "net10.0", "WpfStudio.ProfilingHost.dll");

    [Fact]
    public async Task AnAgentRecordsAProcessAndFindsWhereItsTimeWent()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var profiler = new TraceProfilerClient(WorkerPath);
        var host = new StubHost();
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(profiler), new StudioToolProvider(host)]);
        var agent = await test.ConnectAsync();

        // Find the process, record it while it works, stop.
        Assert.Contains((await agent.CallAsync("trace_list_processes")).Items("processes"), p => p.GetProperty("processId").GetInt32() == fixture.Process.Id && p.Str("runtime") == ".NET");
        var recording = await agent.CallAsync("trace_start", new { processId = fixture.Process.Id, providers = new[] { "WpfStudio-TraceWorkload" } });
        string recordingId = recording.Str("recordingId");
        Assert.StartsWith(test.Directory, recording.Str("tracePath"), StringComparison.Ordinal);
        await fixture.CommandAsync("run");
        Assert.Equal(recordingId, (await agent.CallAsync("trace_list")).Items("recordings").Single().Str("recordingId"));
        var status = await agent.CallAsync("trace_status", new { recordingId });
        Assert.True(status.Num("traceFileMb") > 0);
        Assert.False(status.GetProperty("processExited").GetBoolean());
        Assert.Contains("already being recorded", await agent.FailAsync("trace_start", new { processId = fixture.Process.Id }));
        var overview = await agent.CallAsync("trace_stop", new { recordingId });
        string sessionId = overview.Str("sessionId");

        // The overview is enough to know what kind of problem this is.
        Assert.Equal("WpfStudio.TraceWorkload", overview.Str("process"));
        Assert.True(overview.GetProperty("complete").GetBoolean());
        Assert.Contains(overview.Items("timeByState"), s => s.Str("state") == "running" && s.Num("ms") > 300);
        Assert.Contains(overview.Items("timeByState"), s => s.Str("state") == "blocked_on_task");
        Assert.Equal("Main thread", overview.Items("threads").First().Str("name"));
        Assert.Equal(25, overview.GetProperty("events").GetProperty("exceptions").GetInt32());
        string[] findings = [.. overview.Items("findings").Select(f => f.Str("id"))];
        Assert.Contains("lock-contention", findings);
        Assert.Contains("sync-over-async", findings);
        var blocking = overview.Items("findings").Single(f => f.Str("id") == "sync-over-async");
        Assert.NotEmpty(blocking.Str("guidance"));
        Assert.Contains(blocking.Items("evidence"), e => e.Str("label").Contains("Waits.BlockOnTask", StringComparison.Ordinal) && e.TryGetProperty("frameId", out _));
        Assert.Equal(sessionId, (await agent.CallAsync("trace_list")).Items("traces").Single().Str("sessionId"));
        Assert.Equal(overview.GetProperty("samples").GetInt32(), (await agent.CallAsync("trace_summary", new { sessionId })).GetProperty("samples").GetInt32());

        // Hot spots, then who calls the hottest method.
        var spots = await agent.CallAsync("trace_hot_spots", new { sessionId, limit = 5 });
        Assert.Equal("ms", spots.Str("unit"));
        var hash = spots.Items("methods").First();
        Assert.Equal("WpfStudio.TraceWorkload.Orders.Hash(int)", hash.Str("method"));
        Assert.InRange(hash.Num("selfPercent"), 50, 100);
        var method = await agent.CallAsync("trace_method", new { sessionId, frameId = hash.GetProperty("frameId").GetInt32() });
        string[] callers = [.. method.Items("callers").Select(c => c.Str("method"))];
        Assert.Contains("WpfStudio.TraceWorkload.Orders.PriceOrder(int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Orders.RenderReceipt(int)", callers);
        // By name works as well, and a name that fits several methods is answered with the choices.
        Assert.Equal(hash.GetProperty("frameId").GetInt32(), (await agent.CallAsync("trace_method", new { sessionId, method = "Orders.Hash" })).GetProperty("frameId").GetInt32());
        string several = await agent.FailAsync("trace_method", new { sessionId, method = "Orders." });
        Assert.Contains("matches several methods", several);
        Assert.Contains(" = WpfStudio.TraceWorkload.Orders.Checkout(int)", several);
        Assert.Contains("trace_hot_spots", await agent.FailAsync("trace_method", new { sessionId, method = "NoSuchMethod" }));
        Assert.Contains("Give frameId or method", await agent.FailAsync("trace_method", new { sessionId }));

        // The call tree, limited to the main thread, then expanded below one node.
        int mainThread = overview.Items("threads").First().GetProperty("threadId").GetInt32();
        var tree = await agent.CallAsync("trace_call_tree", new { sessionId, threadIds = new[] { mainThread }, depth = 6, minPercent = 2 });
        var checkout = tree.Items("nodes").Single(n => n.Str("method") == "WpfStudio.TraceWorkload.Orders.Checkout(int)");
        var price = tree.Items("nodes").Single(n => n.Str("method") == "WpfStudio.TraceWorkload.Orders.PriceOrder(int)");
        Assert.Equal(checkout.GetProperty("depth").GetInt32() + 1, price.GetProperty("depth").GetInt32());
        Assert.InRange(price.Num("total") / checkout.Num("total"), 0.55, 0.78);
        var below = await agent.CallAsync("trace_call_tree", new { sessionId, threadIds = new[] { mainThread }, rootNodeId = checkout.GetProperty("nodeId").GetInt32(), depth = 1, minPercent = 0 });
        Assert.All(below.Items("nodes"), n => Assert.Equal(0, n.GetProperty("depth").GetInt32()));
        Assert.Contains(below.Items("nodes"), n => n.Str("method") == "WpfStudio.TraceWorkload.Orders.RenderReceipt(int)");
        // Other questions of the same tree: what waited, what allocated, what threw.
        // A share of all blocked time would depend on how long the workload sat idle reading its next command, which grows on a busy
        // machine (1.9 s of 2.6 s on one runner, leaving Nap's 100 ms under 5%): nodes of at least 50 ms are asked for instead.
        double blockedMs = (await agent.CallAsync("trace_call_tree", new { sessionId, time = "blocked", depth = 1, minPercent = 100 })).Num("total");
        var waiting = await agent.CallAsync("trace_call_tree", new { sessionId, time = "blocked", depth = 8, minPercent = Math.Min(100, 100 * 50 / blockedMs) });
        Assert.Contains(waiting.Items("nodes"), n => n.Str("method") == "WpfStudio.TraceWorkload.Inventory.Nap(int)");
        Assert.DoesNotContain(waiting.Items("nodes"), n => n.Str("method") == "WpfStudio.TraceWorkload.Orders.Hash(int)");
        var allocated = await agent.CallAsync("trace_hot_spots", new { sessionId, metric = "allocations", limit = 3 });
        Assert.Equal(("bytes", "WpfStudio.TraceWorkload.Catalog.LoadImages(int)"), (allocated.Str("unit"), allocated.Items("methods").First().Str("method")));
        var thrown = await agent.CallAsync("trace_hot_spots", new { sessionId, metric = "exceptions", search = "Validate" });
        Assert.Equal(25, thrown.Items("methods").Single().Num("self"));
        var nothing = await agent.CallAsync("trace_call_tree", new { sessionId, startMs = 0.0, endMs = 0.001 });
        Assert.Empty(nothing.Items("nodes"));
        Assert.Contains("No samples match", nothing.Str("note"));
        Assert.Contains("startMs before endMs", await agent.FailAsync("trace_call_tree", new { sessionId, startMs = 50.0, endMs = 10.0 }));

        // When it happened.
        var timeline = await agent.CallAsync("trace_timeline", new { sessionId, buckets = 30 });
        var lane = timeline.Items("threads").First();
        Assert.Equal(30, lane.Str("states").Length);
        Assert.Contains('R', lane.Str("states"));
        Assert.Contains('S', lane.Str("states"));
        Assert.Matches("^[RNWLSOT. ]+$", lane.Str("states"));
        Assert.Equal(30, timeline.Items("cpuCores").Count());
        Assert.Contains("R running", timeline.Str("legend"));
        Assert.Equal(25, timeline.GetProperty("eventCounts").GetProperty("exception").GetInt32());
        var placed = timeline.Items("events").Single(e => e.Str("title") == "PlaceOrder");
        Assert.Contains(timeline.Items("counters"), c => c.Str("name") == "cpu-usage");
        var zoomed = await agent.CallAsync("trace_timeline", new { sessionId, startMs = placed.Num("timeMs"), endMs = placed.Num("timeMs") + placed.Num("durationMs"), buckets = 10, maxThreads = 2 });
        Assert.Equal(placed.Num("timeMs"), zoomed.Num("startMs"), 1);
        Assert.True(zoomed.Items("threads").Count() <= 2);

        // Exact durations: spans, grouped and one by one, with paging.
        var spans = await agent.CallAsync("trace_events", new { sessionId, kind = "span", orderBy = "duration" });
        Assert.Equal("PlaceOrder", spans.Items("events").First().Str("title"));
        int order = spans.Items("events").First().GetProperty("eventId").GetInt32();
        Assert.Contains(spans.Items("events"), e => e.Str("title") == "SaveOrder" && e.GetProperty("parentEventId").GetInt32() == order);
        var detail = await agent.CallAsync("trace_event", new { sessionId, eventId = order, maxFrames = 3 });
        Assert.Equal("4711", detail.GetProperty("properties").Str("order.id"));
        // Names reach the model as they are written in code, not as escape sequences.
        Assert.DoesNotContain("\\u00", McpClientExtensions.Text(await agent.CallToolAsync("trace_hot_spots", new Dictionary<string, object?> { ["sessionId"] = sessionId, ["userCodeOnly"] = false, ["limit"] = 200 })));
        Assert.Equal(3, detail.Items("stack").Count());
        Assert.True(detail.GetProperty("stackTruncated").GetBoolean());
        var firstPage = await agent.CallAsync("trace_events", new { sessionId, kind = "exception", limit = 10 });
        Assert.Equal((25, 10, 10), (firstPage.GetProperty("total").GetInt32(), firstPage.Items("events").Count(), firstPage.GetProperty("nextOffset").GetInt32()));
        var lastPage = await agent.CallAsync("trace_events", new { sessionId, kind = "exception", limit = 10, offset = 20 });
        Assert.Equal(5, lastPage.Items("events").Count());
        Assert.False(lastPage.TryGetProperty("nextOffset", out _));
        var groups = await agent.CallAsync("trace_event_groups", new { sessionId, kind = "exception", orderBy = "count" });
        var exceptions = groups.Items("groups").Single();
        Assert.Equal(("System.InvalidOperationException", 25), (exceptions.Str("title"), exceptions.GetProperty("count").GetInt32()));
        Assert.StartsWith("Order line", (await agent.CallAsync("trace_event", new { sessionId, eventId = exceptions.GetProperty("longestEventId").GetInt32() })).GetProperty("event").Str("detail"), StringComparison.Ordinal);
        var locks = await agent.CallAsync("trace_event_groups", new { sessionId, kind = "contention" });
        Assert.Contains(locks.Items("groups"), g => g.Str("title") == "Lock taken in Inventory.WaitForStock" && g.Num("maxMs") > 80);

        // A trace compared with itself has no differences; exports land in the trace folder and nowhere else.
        var same = await agent.CallAsync("trace_compare", new { baselineSessionId = sessionId, sessionId });
        Assert.Equal(0, same.Num("deltaPercent"));
        Assert.All(same.Items("methods"), m => Assert.Equal(0, m.Num("selfDelta")));
        var export = await agent.CallAsync("trace_export", new { sessionId, fileName = "checkout" });
        Assert.Equal(Path.Combine(test.Directory, "exports", "checkout.speedscope.json"), export.Str("path"));
        Assert.True(File.Exists(export.Str("path")));
        Assert.Equal(Path.Combine(test.Directory, "exports", "checkout (2).speedscope.json"), (await agent.CallAsync("trace_export", new { sessionId, fileName = "checkout" })).Str("path"));
        // A copy of the recording has the format the process was recorded in.
        Assert.EndsWith(".nettrace", (await agent.CallAsync("trace_export", new { sessionId, format = "recording" })).Str("path"), StringComparison.Ordinal);
        foreach (string name in new[] { "../escape", Path.Combine(Path.GetTempPath(), "elsewhere"), "..", "" })
            Assert.Contains("plain file name", await agent.FailAsync("trace_export", new { sessionId, fileName = name }));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(test.Directory)!, "escape*"));

        // Showing the user: the IDE is asked to bring the trace forward on the method.
        await agent.CallAsync("studio_show_trace", new { sessionId, view = "flame_graph", method = "Orders.Hash", startMs = 10.0, endMs = 200.0 });
        Assert.Equal($"show {sessionId} FlameGraph Orders.Hash 10-200", host.Calls.Single());
        Assert.Contains("not open in the profiler", await agent.FailAsync("studio_show_trace", new { sessionId = "closed" }));

        // Closing, and what a tool says about a trace that is gone.
        await agent.CallAsync("trace_close", new { sessionId });
        await agent.CallAsync("trace_close", new { sessionId });
        string gone = await agent.FailAsync("trace_summary", new { sessionId });
        Assert.Contains($"There is no open trace '{sessionId}'", gone);
        Assert.DoesNotContain("An error occurred", gone);
        var reopened = await agent.CallAsync("trace_open", new { path = overview.Str("tracePath") });
        Assert.Equal(overview.GetProperty("samples").GetInt32(), reopened.GetProperty("samples").GetInt32());
        Assert.Contains(".nettrace", await agent.FailAsync("trace_open", new { path = export.Str("path") }));
        // A file with the right name and the wrong contents is answered in words too, not with the protocol's generic error.
        string garbage = Path.Combine(test.Directory, "garbage.nettrace");
        await File.WriteAllTextAsync(garbage, "this is not a trace");
        string unreadable = await agent.FailAsync("trace_open", new { path = garbage });
        Assert.Contains("not a readable .nettrace recording", unreadable);
        Assert.DoesNotContain("An error occurred", unreadable);
        Assert.False(fixture.Process.HasExited);

        // The user can see what the agent did, and what it was told when a call failed.
        var log = test.Activity.Recent;
        Assert.Contains(log, a => a is { Tool: "trace_stop", Error: null, Client: "test-agent 9.9" } && a.DurationMs > 0);
        Assert.Contains(log, a => a.Tool == "trace_summary" && a.Error?.Contains("no open trace", StringComparison.Ordinal) == true);
        Assert.Contains(log, a => a.Tool == "trace_export" && a.Error?.Contains("plain file name", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task AnAgentAllowedToStartProgramsRecordsOneFromItsFirstInstructionToItsEnd()
    {
        await using var profiler = new TraceProfilerClient(WorkerPath);
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(profiler)], allowLaunch: true);
        var agent = await test.ConnectAsync();
        Assert.Contains("There is no file at", await agent.FailAsync("trace_start", new { program = Path.Combine(test.Directory, "missing.exe") }));
        Assert.Contains("exactly one of processId", await agent.FailAsync("trace_start", new { processId = 1, program = TraceWorkloadProcess.Assembly }));
        Assert.Contains("exactly one of processId", await agent.FailAsync("trace_start"));

        var recording = await agent.CallAsync("trace_start", new { program = TraceWorkloadProcess.Assembly, arguments = new[] { "--startup-work", "--once" }, allocations = false, spans = false });
        var reports = new List<ProgressNotificationValue>();
        // The program runs one round and ends by itself; waiting for it is one call, which reports while it waits.
        var overview = await agent.CallAsync("trace_stop", new { recordingId = recording.Str("recordingId"), waitSeconds = 120 }, new SynchronousProgress(reports));
        Assert.Equal("WpfStudio.TraceWorkload", overview.Str("process"));
        Assert.InRange(overview.Num("durationMs"), 500, 60_000);
        lock (reports) Assert.Contains(reports, r => r.Message!.StartsWith("Recording WpfStudio.TraceWorkload", StringComparison.Ordinal) && r.Total == 120);
        var startup = await agent.CallAsync("trace_hot_spots", new { sessionId = overview.Str("sessionId"), search = "Startup.Warm", orderBy = "total" });
        Assert.InRange(startup.Items("methods").Single().Num("total"), 100, 400);
        Assert.Contains("between 0 and 600", await agent.FailAsync("trace_stop", new { recordingId = "x", waitSeconds = 601 }));
        Assert.Contains("no open recording 'x'", await agent.FailAsync("trace_stop", new { recordingId = "x" }));
        await agent.CallAsync("trace_discard", new { recordingId = "x" });
    }

    /// <summary>
    /// The desktop runtime is recorded another way, with Windows event tracing, which only an administrator on Windows
    /// may use: the build machines. To an agent it is the same tools, and a trace file of another kind.
    /// </summary>
    [Fact]
    public async Task AnAgentRecordsADotNetFrameworkProcessWithTheSameTools()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.False(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "The build machine is expected to run its tests as an administrator.");
            return;
        }
        using var fixture = await TraceWorkloadProcess.StartAsync(framework: true);
        await using var profiler = new TraceProfilerClient(WorkerPath);
        await using var test = await McpTestServer.StartAsync([new TracingToolProvider(profiler)]);
        var agent = await test.ConnectAsync();

        Assert.Contains((await agent.CallAsync("trace_list_processes")).Items("processes"), p => p.GetProperty("processId").GetInt32() == fixture.Process.Id && p.Str("runtime") == ".NET Framework");
        var recording = await agent.CallAsync("trace_start", new { processId = fixture.Process.Id });
        string recordingId = recording.Str("recordingId");
        Assert.StartsWith(test.Directory, recording.Str("tracePath"), StringComparison.Ordinal);
        Assert.EndsWith(".etl", recording.Str("tracePath"), StringComparison.Ordinal);
        await fixture.CommandAsync("run");
        // What Windows knows about the process stands in for the counters the desktop runtime does not publish.
        Assert.Contains((await agent.CallAsync("trace_status", new { recordingId })).Items("counters"), c => c.Str("name") == "working-set");
        var overview = await agent.CallAsync("trace_stop", new { recordingId });
        string sessionId = overview.Str("sessionId");

        Assert.Equal("WpfStudio.TraceWorkload", overview.Str("process"));
        Assert.StartsWith(".NET Framework", overview.Str("runtime"), StringComparison.Ordinal);
        Assert.True(overview.GetProperty("complete").GetBoolean(), string.Join(" ", overview.Items("limits").Select(l => l.GetString())));
        Assert.Contains(overview.Items("timeByState"), s => s.Str("state") == "running" && s.Num("ms") > 300);
        Assert.Contains(overview.Items("timeByState"), s => s.Str("state") == "blocked_on_task");
        Assert.Equal("Main thread", overview.Items("threads").First().Str("name"));
        Assert.Equal(25, overview.GetProperty("events").GetProperty("exceptions").GetInt32());
        string[] findings = [.. overview.Items("findings").Select(f => f.Str("id"))];
        Assert.Contains("lock-contention", findings);
        Assert.Contains("sync-over-async", findings);
        Assert.Contains(overview.Items("limits"), l => l.GetString()!.StartsWith("Windows recorded this trace", StringComparison.Ordinal));
        var hash = (await agent.CallAsync("trace_hot_spots", new { sessionId, limit = 5 })).Items("methods").First();
        Assert.Equal("WpfStudio.TraceWorkload.Orders.Hash(int)", hash.Str("method"));
        Assert.InRange(hash.Num("selfPercent"), 50, 100);

        // The recording is one .etl file, written where the IDE keeps traces, and a copy of it opens as the same trace.
        Assert.Equal(recording.Str("tracePath"), overview.Str("tracePath"));
        var export = await agent.CallAsync("trace_export", new { sessionId, format = "recording", fileName = "desktop" });
        Assert.Equal(Path.Combine(test.Directory, "exports", "desktop.etl"), export.Str("path"));
        var reopened = await agent.CallAsync("trace_open", new { path = export.Str("path") });
        Assert.Equal(overview.GetProperty("samples").GetInt32(), reopened.GetProperty("samples").GetInt32());
        Assert.Equal(fixture.Process.Id, reopened.GetProperty("processId").GetInt32());
        await agent.CallAsync("trace_close", new { sessionId });
        Assert.False(fixture.Process.HasExited);
    }

    private sealed class SynchronousProgress(List<ProgressNotificationValue> reports) : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value)
        {
            lock (reports) reports.Add(value);
        }
    }

    [Fact]
    public async Task TheWorkspaceToolsAnswerFromTheIdeAndCheckWhatTheyAreGiven()
    {
        var host = new StubHost { Workspace = new("1.2.3", "/src/Shop.sln", [new("Shop", "/src/Shop/Shop.csproj", "net10.0-windows", "/src/Shop/bin/Debug/net10.0-windows/Shop.dll", true)], "/traces") };
        await using var test = await McpTestServer.StartAsync([new StudioToolProvider(host)]);
        var agent = await test.ConnectAsync();
        var workspace = await agent.CallAsync("studio_get_workspace");
        Assert.Equal("/src/Shop.sln", workspace.Str("path"));
        Assert.False(workspace.TryGetProperty("note", out _));
        var project = workspace.Items("projects").Single();
        Assert.Equal(("Shop", "/src/Shop/bin/Debug/net10.0-windows/Shop.dll", true), (project.Str("name"), project.Str("outputPath"), project.GetProperty("executable").GetBoolean()));

        var symbol = (await agent.CallAsync("studio_find_symbol", new { query = " Checkout " })).Items("symbols").Single();
        Assert.Equal(("Shop.Orders", "/src/Orders.cs", 42), (symbol.Str("container"), symbol.Str("path"), symbol.GetProperty("line").GetInt32()));
        Assert.Contains("Nothing in the open workspace", (await agent.CallAsync("studio_find_symbol", new { query = "Nope" })).Str("note"));
        Assert.Contains("simple name only", await agent.FailAsync("studio_find_symbol", new { query = "Shop.Orders.Checkout(int)" }));

        string file = typeof(McpTracingToolsTests).Assembly.Location;
        await agent.CallAsync("studio_open_file", new { path = file, line = 12 });
        Assert.Equal($"open {Path.GetFileName(file)}:12", host.Calls.Single());
        Assert.Contains("There is no file at", await agent.FailAsync("studio_open_file", new { path = file + ".missing" }));
        Assert.Contains("1-based", await agent.FailAsync("studio_open_file", new { path = file, line = 0 }));
        Assert.Contains("both startMs and endMs", await agent.FailAsync("studio_show_trace", new { sessionId = "s", startMs = 5.0 }));
        Assert.Single(host.Calls);
        // A missing required argument is the caller's mistake in the protocol's own terms, and says which.
        var missing = await agent.CallToolAsync("studio_open_file", new Dictionary<string, object?>());
        Assert.True(missing.IsError);
    }
}
