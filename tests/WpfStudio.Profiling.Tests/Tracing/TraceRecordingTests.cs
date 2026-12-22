using System.Diagnostics;
using System.Text.Json;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Profiling.Tracing;

namespace WpfStudio.Profiling.Tests.Tracing;

/// <summary>
/// Records the trace workload fixture, a real process whose work has a known shape, and checks that the analysis
/// reports that shape. Times are compared loosely: a loaded build machine stretches them.
/// </summary>
public sealed class TraceRecordingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfstudio-trace-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task RecordingARunningProcessExplainsWhatItDid()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var engine = new TraceProfilerEngine();
        Assert.Contains(await engine.GetTraceableProcessesAsync(), p => p.Id == fixture.Process.Id && p.RuntimeHint == ".NET");
        var started = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id, Options: new(Providers: ["WpfStudio-TraceWorkload"])));
        Assert.Equal(fixture.Process.Id, started.ProcessId);
        Assert.Contains("already being recorded", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, fixture.Process.Id)))).Message);
        await fixture.CommandAsync("run");
        // The runtime publishes its counters once a second; the recording shows them while it runs.
        var status = await WaitForAsync(() => engine.GetRecordingStatusAsync(started.RecordingId), s => s.Counters.Count > 0 && s.BytesWritten > 0);
        Assert.Contains(status.Counters, c => c.Name == "cpu-usage");
        Assert.False(status.TargetExited);
        Assert.Null(status.Error);
        var summary = await engine.StopRecordingAsync(started.RecordingId);

        Assert.Equal("WpfStudio.TraceWorkload", summary.ProcessName);
        Assert.Equal(fixture.Process.Id, summary.ProcessId);
        Assert.StartsWith(".NET 10.", summary.Runtime, StringComparison.Ordinal);
        Assert.True(summary.IsComplete);
        Assert.True(summary.SampleCount > 500, $"{summary.SampleCount} samples");
        Assert.InRange(summary.SampleIntervalMs, 0.3, 10);
        Assert.True(File.Exists(summary.Source));
        var main = Assert.Single(summary.Threads, t => t.Kind == "Main");
        Assert.Equal("Main thread", main.Name);
        Assert.Contains(summary.Threads, t => t.Name == "Thread: Inventory.Contend");
        Assert.Contains("cpu-usage", summary.CounterNames);
        string id = summary.SessionId;

        // Checkout spends two thirds of its time pricing and one third rendering, and both end up in Hash.
        var tree = await engine.GetCallTreeAsync(new(id, new(ThreadIds: [main.ThreadId], UserCodeOnly: true), Depth: 6, MaxNodes: 400));
        TraceCallTreeNode Node(string method) => tree.Nodes.Where(n => n.Method.StartsWith("WpfStudio.TraceWorkload." + method, StringComparison.Ordinal)).MaxBy(n => n.Inclusive)
            ?? throw new Xunit.Sdk.XunitException(method + " is not in the call tree:\n" + string.Join("\n", tree.Nodes.Select(n => new string(' ', n.Depth * 2) + n.Method + " " + n.Inclusive.ToString("N0"))));
        var checkout = Node("Orders.Checkout");
        Assert.InRange(checkout.Inclusive, 330, 700);
        // Hash runs by the clock, so the run is 300 ms of pricing and 150 ms of rendering, and each sample counts the time to
        // the next. Only a gap longer than twenty intervals, a sampler held up on a busy machine, loses time, and it is lost
        // from whichever method was running then. The bound above lets Checkout lose up to 120 ms, so the shares can be held
        // no tighter than that loss taken wholly from one side: 180 / 330 to 300 / 330 for pricing, 30 / 330 to 150 / 330 for rendering.
        Assert.InRange(Node("Orders.PriceOrder").Inclusive / checkout.Inclusive, 0.54, 0.92);
        Assert.InRange(Node("Orders.RenderReceipt").Inclusive / checkout.Inclusive, 0.08, 0.46);
        Assert.Equal(checkout.NodeId, Node("Orders.PriceOrder").ParentNodeId);
        Assert.Equal("WpfStudio.TraceWorkload", checkout.Module);
        Assert.True(checkout.IsUserCode);

        var spots = await engine.GetHotSpotsAsync(new(id, new(UserCodeOnly: true), Sort: "inclusive"));
        var hash = Assert.Single(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Hash(int)");
        Assert.InRange(hash.Inclusive, 500, 1400);
        // Seven frames of Descend are on the stack; its time counts once: 120 ms, not seven times that. A sampler held up on
        // a busy machine can lose up to 120 ms from whichever method was running (see Checkout above), so the lower bound only
        // says that Descend was seen at all.
        var descend = Assert.Single(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Descend(int, int)");
        Assert.InRange(descend.Inclusive, 10, 260);
        var callers = (await engine.GetMethodAsync(new(id, hash.FrameId, new(UserCodeOnly: true)))).Callers.Select(c => c.Method).ToArray();
        Assert.Contains("WpfStudio.TraceWorkload.Orders.PriceOrder(int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Orders.RenderReceipt(int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Orders.Descend(int, int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Waits.AwaitWork() [async]", callers);

        // What the threads waited for.
        double State(TraceThreadState state) => summary.States.Single(s => s.State == state).Ms;
        Assert.InRange(State(TraceThreadState.Lock), 70, 300);
        Assert.InRange(State(TraceThreadState.Sleep), 300, 900);
        Assert.InRange(State(TraceThreadState.BlockedOnTask), 100, 500);
        var wall = await engine.GetCallTreeAsync(new(id, new(States: TraceStates.Sleep, UserCodeOnly: true), Depth: 6));
        Assert.Contains(wall.Nodes, n => n.Method == "WpfStudio.TraceWorkload.Inventory.Nap(int)" && n.Self is > 60 and < 250);

        // Events the runtime measured exactly.
        // The longest wait first: the event the holder thread signals with can add a contended lock of microseconds.
        var contention = (await engine.GetEventsAsync(new(id, TraceEventKind.Contention, Sort: "duration"))).Items[0];
        Assert.Equal("Lock taken in Inventory.WaitForStock", contention.Title);
        Assert.InRange(contention.DurationMs, 80, 400);
        var waiting = await engine.GetEventAsync(new(id, contention.EventId));
        Assert.Contains(waiting.Stack, f => f.Method == "WpfStudio.TraceWorkload.Inventory.Contend(int)");
        var thrown = await engine.GetEventGroupsAsync(new(id, TraceEventKind.Exception));
        Assert.Equal(("System.InvalidOperationException", 25), (Assert.Single(thrown.Items).Title, thrown.Items[0].Count));
        Assert.StartsWith("Order line", (await engine.GetEventAsync(new(id, thrown.Items[0].LongestEventId))).Event.Detail, StringComparison.Ordinal);
        Assert.Equal(25, (await engine.GetHotSpotsAsync(new(id, new(Metric: TraceMetric.Exceptions, UserCodeOnly: true)))).Items.Single(s => s.Method == "WpfStudio.TraceWorkload.Failures.Validate(int)").Self);
        var collections = await engine.GetEventsAsync(new(id, TraceEventKind.GarbageCollection));
        Assert.Contains(collections.Items, gc => gc.Title == "Gen 2 blocking collection" && gc.Detail.StartsWith("Induced", StringComparison.Ordinal));
        var allocated = await engine.GetHotSpotsAsync(new(id, new(Metric: TraceMetric.Allocations, UserCodeOnly: true)));
        Assert.Equal("bytes", allocated.Unit);
        Assert.Equal("WpfStudio.TraceWorkload.Catalog.LoadImages(int)", allocated.Items[0].Method);
        Assert.InRange(allocated.Items[0].Self, 12e6, 40e6);
        Assert.True(summary.Totals.JitCount > 0 && summary.Totals.JitMs > 0);

        // Spans carry their own start and duration, and know their parent.
        var spans = (await engine.GetEventsAsync(new(id, TraceEventKind.Span))).Items;
        var order = Assert.Single(spans, s => s.Title == "PlaceOrder");
        var load = Assert.Single(spans, s => s.Title == "LoadCustomer");
        var save = Assert.Single(spans, s => s.Title == "SaveOrder");
        Assert.Equal((order.EventId, order.EventId, -1), (load.ParentEventId, save.ParentEventId, order.ParentEventId));
        Assert.InRange(load.DurationMs, 35, 150);
        Assert.InRange(save.DurationMs, 75, 250);
        Assert.True(order.DurationMs >= load.DurationMs + save.DurationMs);
        Assert.True(load.TimeMs >= order.TimeMs && save.TimeMs >= load.TimeMs + load.DurationMs - 1);
        Assert.Equal("WpfStudio.TraceWorkload · db.table=Customers", load.Detail);
        Assert.Contains((await engine.GetEventAsync(new(id, order.EventId))).Properties, p => p is { Name: "order.id", Value: "4711" });
        Assert.Contains((await engine.GetEventAsync(new(id, order.EventId))).Stack, f => f.Method == "WpfStudio.TraceWorkload.Spans.PlaceOrder(int)");
        var custom = (await engine.GetEventsAsync(new(id, TraceEventKind.Custom))).Items;
        var import = Assert.Single(custom, e => e.Title == "WpfStudio-TraceWorkload/Import");
        Assert.InRange(import.DurationMs, 55, 250);
        Assert.Equal("file=orders.csv; rows=128", import.Detail);
        Assert.Equal("name=imported, value=128", Assert.Single(custom, e => e.Title == "WpfStudio-TraceWorkload/Milestone").Detail);

        Assert.Contains(summary.Findings, f => f.Id == "lock-contention");
        Assert.Contains(summary.Findings, f => f.Id == "sync-over-async" && f.Items.Any(i => i.Label.StartsWith("WpfStudio.TraceWorkload.Waits.", StringComparison.Ordinal)));
        Assert.Contains(summary.Findings, f => f.Id == "exceptions");

        var timeline = await engine.GetTimelineAsync(new(id, Buckets: 200));
        Assert.Equal(main.ThreadId, timeline.Lanes[0].ThreadId);
        Assert.Contains(timeline.Lanes[0].States, s => s == (byte)TraceThreadState.Running);
        Assert.Contains(timeline.Lanes[0].States, s => s == (byte)TraceThreadState.Sleep);
        Assert.Contains(timeline.Markers, m => m.Kind == TraceEventKind.Span && m.Title == "PlaceOrder");
        Assert.Contains(timeline.Counters, c => c.Name == "cpu-usage" && c.Points.Count > 0);
        var flame = await engine.GetFlameGraphAsync(new(id, new(UserCodeOnly: true)));
        Assert.Contains(flame.Frames, f => f.Method == "WpfStudio.TraceWorkload.Orders.Checkout(int)");

        // The recording is an ordinary .nettrace file: a copy opens as the same trace, and compares equal to itself.
        string copy = await engine.ExportAsync(new(id, Path.Combine(_directory, "copy", "run.nettrace")));
        var reopened = await engine.OpenTraceAsync(copy);
        Assert.Equal(summary.SampleCount, reopened.SampleCount);
        Assert.NotEqual(summary.SessionId, reopened.SessionId);
        var comparison = await engine.CompareAsync(new(id, reopened.SessionId, new(UserCodeOnly: true)));
        Assert.Equal(comparison.BaselineTotal, comparison.Total, 3);
        Assert.All(comparison.Methods, m => Assert.Equal(m.BaselineSelf, m.Self, 3));
        string speedscope = await engine.ExportAsync(new(id, Path.Combine(_directory, "run.speedscope.json"), "speedscope"));
        using (var document = JsonDocument.Parse(await File.ReadAllTextAsync(speedscope)))
        {
            Assert.Contains(document.RootElement.GetProperty("shared").GetProperty("frames").EnumerateArray(), f => f.GetProperty("name").GetString() == "WpfStudio.TraceWorkload.Orders.Hash(int)");
            var profile = document.RootElement.GetProperty("profiles").EnumerateArray().First(p => p.GetProperty("name").GetString()!.StartsWith("Main thread", StringComparison.Ordinal));
            Assert.Equal(profile.GetProperty("samples").GetArrayLength(), profile.GetProperty("weights").GetArrayLength());
            Assert.True(profile.GetProperty("endValue").GetDouble() > 500);
        }
        Assert.Contains("not an export format", (await Assert.ThrowsAsync<ArgumentException>(() => engine.ExportAsync(new(id, Path.Combine(_directory, "x"), "pdf")))).Message);

        await engine.CloseTraceAsync(id);
        Assert.Contains("no open trace", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.GetSummaryAsync(id))).Message);
        Assert.Equal(reopened.SampleCount, (await engine.GetSummaryAsync(reopened.SessionId)).SampleCount);
        Assert.False(fixture.Process.HasExited);
    }

    [Fact]
    public async Task StartingAProgramRecordsItsFirstMoments()
    {
        await using var engine = new TraceProfilerEngine();
        var started = await engine.StartRecordingAsync(new(_directory, Launch: new("dotnet", [TraceWorkloadProcess.Assembly, "--startup-work", "--once"]), Options: new(Allocations: false, Spans: false)));
        using var process = Process.GetProcessById(started.ProcessId);
        // The program runs one round and ends by itself; the recording notices.
        var status = await WaitForAsync(() => engine.GetRecordingStatusAsync(started.RecordingId), s => s.TargetExited, seconds: 60);
        Assert.True(status.BytesWritten > 0);
        // A program that has ended cannot answer a request to stop; stopping does not wait for one.
        var clock = Stopwatch.StartNew();
        var summary = await engine.StopRecordingAsync(started.RecordingId);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Stopping took {clock.Elapsed.TotalSeconds:N0} s.");
        Assert.Equal("WpfStudio.TraceWorkload", summary.ProcessName);
        Assert.True(summary.IsComplete, string.Join(" ", summary.Limits));
        var spots = await engine.GetHotSpotsAsync(new(summary.SessionId, new(UserCodeOnly: true), Sort: "inclusive"));
        // Warm runs before Main prints anything: only a recording that began with the process can contain it.
        Assert.InRange(Assert.Single(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Startup.Warm(int)").Inclusive, 100, 400);
        Assert.Contains(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Checkout(int)");
        // Informational runtime events carry no allocation samples, and spans were not asked for.
        Assert.Equal((0, 0), (summary.Totals.AllocationSamples, summary.Totals.SpanCount));
        Assert.Equal(25, summary.Totals.ExceptionCount);
    }

    [Fact]
    public async Task ProcessesThatCannotBeRecordedAreRefusedWithAReason()
    {
        await using var engine = new TraceProfilerEngine();
        Assert.Contains("cannot record itself", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, Environment.ProcessId)))).Message);
        Assert.Contains("is not running", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, int.MaxValue - 7)))).Message);
        Assert.Contains("Choose a process", (await Assert.ThrowsAsync<ArgumentException>(() => engine.StartRecordingAsync(new(_directory)))).Message);
        using var closed = await TraceWorkloadProcess.StartAsync(environment: new() { ["DOTNET_EnableDiagnostics"] = "0" });
        string refused = (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, closed.Process.Id)))).Message;
        Assert.Contains("does not accept a diagnostics connection", refused);
        Assert.Contains("DOTNET_EnableDiagnostics=0", refused);
        Assert.DoesNotContain(await engine.GetTraceableProcessesAsync(), p => p.Id == closed.Process.Id);
        Assert.Contains("Could not start", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, Launch: new(Path.Combine(_directory, "missing-program")))))).Message);
        Assert.Contains("no open recording", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.GetRecordingStatusAsync("nope"))).Message);
        Assert.Contains("listed twice", (await Assert.ThrowsAsync<ArgumentException>(() => engine.StartRecordingAsync(new(_directory, closed.Process.Id, Options: new(Providers: ["A", "a"]))))).Message);
    }

    [Fact]
    public async Task CancellingARecordingDeletesItsFileAndLeavesTheProcessRunning()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var engine = new TraceProfilerEngine();
        var started = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id));
        Assert.True(File.Exists(started.Path));
        await engine.CancelRecordingAsync(started.RecordingId);
        Assert.False(File.Exists(started.Path));
        await engine.CancelRecordingAsync(started.RecordingId);
        // The process is untouched and can be recorded again.
        await fixture.CommandAsync("cpu");
        var again = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id));
        await fixture.CommandAsync("cpu");
        var summary = await engine.StopRecordingAsync(again.RecordingId);
        Assert.Contains((await engine.GetHotSpotsAsync(new(summary.SessionId))).Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Hash(int)");
    }

    [Fact]
    public async Task AProcessIsRecordedOnceHoweverManyAskAtTheSameTime()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var engine = new TraceProfilerEngine();
        // Neither request has connected when the other arrives: the workbench and an agent pressing Record together.
        var requests = Enumerable.Range(0, 4).Select(_ => engine.StartRecordingAsync(new(_directory, fixture.Process.Id))).ToArray();
        var refused = new List<Exception>();
        var started = new List<TraceRecordingStatus>();
        foreach (var request in requests)
        {
            try
            {
                started.Add(await request);
            }
            catch (InvalidOperationException ex)
            {
                refused.Add(ex);
            }
        }
        var recording = Assert.Single(started);
        Assert.Equal(3, refused.Count);
        Assert.All(refused, ex => Assert.Contains("already being recorded", ex.Message));
        Assert.Equal([recording.RecordingId], (await engine.GetRecordingsAsync()).Select(r => r.RecordingId));
        // The refusals took nothing with them: once this one ends, the process can be recorded again.
        await engine.CancelRecordingAsync(recording.RecordingId);
        var again = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id));
        await engine.CancelRecordingAsync(again.RecordingId);
    }

    [Fact]
    public async Task ARecordingStoppedWithNoRoomToShowItIsKeptAndSaysWhereItIs()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var engine = new TraceProfilerEngine();
        var first = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id));
        await fixture.CommandAsync("cpu");
        var opened = new List<string> { (await engine.StopRecordingAsync(first.RecordingId)).SessionId };
        while (opened.Count < TraceProfilerEngine.MaxOpenTraces) opened.Add((await engine.OpenTraceAsync(first.Path)).SessionId);

        var second = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id));
        await fixture.CommandAsync("cpu");
        var full = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StopRecordingAsync(second.RecordingId));
        Assert.Contains("8 traces are open", full.Message);
        Assert.Contains(second.Path, full.Message);
        // The recording ended and its file is whole: with room made, it opens like any other.
        Assert.Empty(await engine.GetRecordingsAsync());
        await engine.CloseTraceAsync(opened[0]);
        var summary = await engine.OpenTraceAsync(second.Path);
        Assert.Contains((await engine.GetHotSpotsAsync(new(summary.SessionId))).Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Hash(int)");
        // Opening a file with no room is refused in the words it always was.
        Assert.Equal("8 traces are open. Close one before opening another.", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.OpenTraceAsync(first.Path))).Message);
    }

    [Fact]
    public async Task AFileThatIsNotATraceIsRefused()
    {
        await using var engine = new TraceProfilerEngine();
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "notes.nettrace");
        await File.WriteAllTextAsync(path, "this is not a trace");
        Assert.Contains("not a readable .nettrace", (await Assert.ThrowsAsync<InvalidDataException>(() => engine.OpenTraceAsync(path))).Message);
        await Assert.ThrowsAsync<FileNotFoundException>(() => engine.OpenTraceAsync(Path.Combine(_directory, "missing.nettrace")));
        Assert.DoesNotContain(Directory.GetFiles(Path.GetTempPath(), "wpfstudio-trace-*.etlx"), f => File.GetCreationTimeUtc(f) > DateTime.UtcNow.AddSeconds(-30) && new FileInfo(f).Length == 0);
    }

    private static async Task<T> WaitForAsync<T>(Func<Task<T>> read, Func<T, bool> done, int seconds = 30)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var value = await read();
            if (done(value)) return value;
            if (clock.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException("The recording did not reach the expected state: " + value);
            await Task.Delay(100);
        }
    }
}
