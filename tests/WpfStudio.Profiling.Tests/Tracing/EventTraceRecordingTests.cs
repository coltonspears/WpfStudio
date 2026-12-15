using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Diagnostics.Tracing.Session;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Profiling.Tracing;
using Xunit.Abstractions;

namespace WpfStudio.Profiling.Tests.Tracing;

/// <summary>
/// Records the trace workload fixture built for .NET Framework, which is recorded with Windows event tracing, and
/// checks for the same shape the modern .NET recording shows. Only Windows can do this, and only an administrator:
/// the build machines are both. Anywhere else these tests have nothing to run.
/// </summary>
public sealed class EventTraceRecordingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfstudio-etw-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool CanRecord()
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (EtwTraceRecorder.CanRecord) return true;
        // A test that quietly does nothing on the build machine would hide a recorder that no longer works.
        Assert.False(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "The build machine is expected to run its tests as an administrator.");
        return false;
    }

    [Fact]
    public async Task RecordingARunningFrameworkProcessExplainsWhatItDid()
    {
        if (!CanRecord()) return;
        using var fixture = await TraceWorkloadProcess.StartAsync(framework: true);
        await using var engine = new TraceProfilerEngine();
        Assert.Contains(await engine.GetTraceableProcessesAsync(), p => p.Id == fixture.Process.Id && p.RuntimeHint == TraceProfilerEngine.FrameworkHint);
        var started = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id, Options: new(Providers: ["WpfStudio-TraceWorkload"])));
        Assert.Equal(fixture.Process.Id, started.ProcessId);
        Assert.EndsWith(".etl", started.Path, StringComparison.Ordinal);
        Assert.Contains("already being recorded", (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, fixture.Process.Id)))).Message);
        await fixture.CommandAsync("run");
        await fixture.CommandAsync("locks");
        // The desktop runtime publishes no counters; the recording shows what Windows knows about the process.
        var status = await WaitForAsync(() => engine.GetRecordingStatusAsync(started.RecordingId), s => s.Counters.Count > 0 && s.BytesWritten > 0);
        Assert.Contains(status.Counters, c => c.Name == "cpu-usage");
        Assert.Contains(status.Counters, c => c.Name == "working-set" && c.Value > 1);
        Assert.False(status.TargetExited);
        Assert.Null(status.Error);
        var clock = Stopwatch.StartNew();
        var summary = await engine.StopRecordingAsync(started.RecordingId);
        output.WriteLine($"Stopping and reading took {clock.Elapsed.TotalSeconds:N1} s; the file is {new FileInfo(summary.Source).Length / 1048576.0:N1} MB.");
        string id = summary.SessionId;
        output.WriteLine(await DescribeAsync(engine, summary));

        Assert.Equal("WpfStudio.TraceWorkload", summary.ProcessName);
        Assert.Equal(fixture.Process.Id, summary.ProcessId);
        Assert.StartsWith(".NET Framework", summary.Runtime, StringComparison.Ordinal);
        Assert.True(summary.IsComplete, string.Join(" ", summary.Limits));
        Assert.True(summary.SampleCount > 500, $"{summary.SampleCount} samples");
        Assert.InRange(summary.SampleIntervalMs, 0.1, 10);
        Assert.Contains(summary.Limits, limit => limit.StartsWith("Windows recorded this trace", StringComparison.Ordinal));
        // One file: the runtime's description of its methods was merged into the recording, and the session is gone.
        Assert.Equal(started.Path, summary.Source);
        Assert.Equal([Path.GetFileName(summary.Source)], Directory.GetFiles(_directory).Select(Path.GetFileName));
        Assert.DoesNotContain(TraceEventSession.GetActiveSessionNames(), name => name.StartsWith("WpfStudio-Trace-", StringComparison.Ordinal));
        var main = Assert.Single(summary.Threads, t => t.Kind == "Main");
        Assert.Equal("Main thread", main.Name);
        Assert.Contains(summary.Threads, t => t.Name == "Thread: Inventory.Contend");

        // Checkout spends two thirds of its time pricing and one third rendering, and both end up in Hash.
        var tree = await engine.GetCallTreeAsync(new(id, new(ThreadIds: [main.ThreadId], UserCodeOnly: true), Depth: 6, MaxNodes: 400));
        TraceCallTreeNode Node(string method) => tree.Nodes.Where(n => n.Method.StartsWith("WpfStudio.TraceWorkload." + method, StringComparison.Ordinal)).MaxBy(n => n.Inclusive)
            ?? throw new Xunit.Sdk.XunitException(method + " is not in the call tree:\n" + string.Join("\n", tree.Nodes.Select(n => new string(' ', n.Depth * 2) + n.Method + " " + n.Inclusive.ToString("N0"))));
        var checkout = Node("Orders.Checkout");
        Assert.InRange(checkout.Inclusive, 330, 700);
        Assert.InRange(Node("Orders.PriceOrder").Inclusive / checkout.Inclusive, 0.55, 0.78);
        Assert.InRange(Node("Orders.RenderReceipt").Inclusive / checkout.Inclusive, 0.22, 0.45);
        Assert.Equal(checkout.NodeId, Node("Orders.PriceOrder").ParentNodeId);
        Assert.Equal("WpfStudio.TraceWorkload", checkout.Module);
        Assert.True(checkout.IsUserCode);
        // Main is the root of the main thread's stacks: what Windows and the runtime ran to get there is not shown.
        Assert.Contains(tree.Nodes, n => n.Depth == 0 && n.Method.StartsWith("WpfStudio.TraceWorkload.Program.Main", StringComparison.Ordinal));

        var spots = await engine.GetHotSpotsAsync(new(id, new(UserCodeOnly: true), Sort: "inclusive"));
        var hash = Assert.Single(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Hash(int)");
        Assert.InRange(hash.Inclusive, 500, 1400);
        // Seven frames of Descend are on the stack; its time counts once.
        var descend = Assert.Single(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Descend(int, int)");
        Assert.InRange(descend.Inclusive, 80, 260);
        var callers = (await engine.GetMethodAsync(new(id, hash.FrameId, new(UserCodeOnly: true)))).Callers.Select(c => c.Method).ToArray();
        Assert.Contains("WpfStudio.TraceWorkload.Orders.PriceOrder(int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Orders.RenderReceipt(int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Orders.Descend(int, int)", callers);
        Assert.Contains("WpfStudio.TraceWorkload.Waits.AwaitWork() [async]", callers);
        // Native code is shown by module, since no symbol files are read: the runtime is in the recording as itself.
        var everything = await engine.GetHotSpotsAsync(new(id, new(States: TraceStates.All), Sort: "inclusive", Take: 2000));
        Assert.Contains(everything.Items, s => s.Method == "[native code in clr.dll]" && s.Module == "clr" && !s.IsUserCode);

        // What the threads waited for, from the context switches Windows logged. The lock of Inventory is waited for
        // three times (120, 60 and 60 ms) and the one of the thread with a synchronization context once (60 ms).
        double State(TraceThreadState state) => summary.States.Single(s => s.State == state).Ms;
        Assert.InRange(State(TraceThreadState.Lock), 240, 520);
        Assert.InRange(State(TraceThreadState.Sleep), 450, 1100);
        Assert.InRange(State(TraceThreadState.BlockedOnTask), 150, 600);
        var wall = await engine.GetCallTreeAsync(new(id, new(States: TraceStates.Sleep, UserCodeOnly: true), Depth: 6));
        Assert.Contains(wall.Nodes, n => n.Method == "WpfStudio.TraceWorkload.Inventory.Nap(int)" && n.Self is > 60 and < 250);
        // Without the 'user code only' fold, the time of a wait is the method's that waits.
        var sleeps = await engine.GetHotSpotsAsync(new(id, new(States: TraceStates.Sleep)));
        Assert.StartsWith("System.Threading.Thread.Sleep(", sleeps.Items[0].Method, StringComparison.Ordinal);

        // Every wait for a lock is an event, whether the runtime reported it or only the place of the wait gave it away:
        // the desktop runtime enters a lock without a managed frame, and does not report the first wait for one.
        var contentions = (await engine.GetEventsAsync(new(id, TraceEventKind.Contention, Sort: "duration"))).Items;
        var contention = contentions[0];
        Assert.Equal("Lock taken in Inventory.WaitForStock", contention.Title);
        Assert.InRange(contention.DurationMs, 80, 400);
        var waiting = await engine.GetEventAsync(new(id, contention.EventId));
        Assert.Contains(waiting.Stack, f => f.Method == "WpfStudio.TraceWorkload.Inventory.Contend(int)");
        Assert.Equal("WpfStudio.TraceWorkload.Inventory.WaitForStock()", waiting.Stack[0].Method);
        Assert.Equal(3, contentions.Count(c => c.Title == "Lock taken in Inventory.WaitForStock" && c.DurationMs is > 35 and < 250));
        Assert.Equal(summary.Totals.ContentionCount, contentions.Count);
        // Waiting for a thread to end blocks inside the runtime too, with no frame that says so. What tells it from a
        // lock is who woke the waiting thread: a thread that had ended. The main thread waits so for the one below.
        Assert.DoesNotContain(contentions, c => c.Title.Contains("RelaySynchronizationContext.Run", StringComparison.Ordinal));
        var joined = await engine.GetHotSpotsAsync(new(id, new(ThreadIds: [main.ThreadId], States: TraceStates.Waiting)));
        Assert.Contains(joined.Items, s => s.Method == "WpfStudio.TraceWorkload.RelaySynchronizationContext.Run(int)" && s.Self is > 80 and < 400);

        // A thread whose synchronization context does its waiting, as a WPF dispatcher's does for the UI thread: what
        // it is blocked on is read through the context's frames, and the time is the method's that waits.
        var relayed = Assert.Single(summary.Threads, t => t.Name == "Thread: RelaySynchronizationContext.Run");
        var onTask = await engine.GetHotSpotsAsync(new(id, new(ThreadIds: [relayed.ThreadId], States: TraceStates.BlockedOnTask), Sort: "inclusive"));
        Assert.Contains(onTask.Items, s => s.Method == "WpfStudio.TraceWorkload.RelaySynchronizationContext.AwaitBlocking(int)" && s.Inclusive is > 40 and < 200);
        var onLock = await engine.GetHotSpotsAsync(new(id, new(ThreadIds: [relayed.ThreadId], States: TraceStates.Lock)));
        Assert.Equal("WpfStudio.TraceWorkload.RelaySynchronizationContext.Enter(int)", onLock.Items[0].Method);
        Assert.InRange(onLock.Items[0].Self, 40, 200);
        Assert.Contains(contentions, c => c.Title == "Lock taken in RelaySynchronizationContext.Enter" && c.DurationMs is > 35 and < 250);
        var blocked = await engine.GetHotSpotsAsync(new(id, new(ThreadIds: [relayed.ThreadId], States: TraceStates.Wall & ~TraceStates.Active), Take: 200));
        Assert.DoesNotContain(blocked.Items, s => s.Method.Contains("SynchronizationContext.Wait", StringComparison.Ordinal) || s.Method.Contains("InvokeWaitMethodHelper", StringComparison.Ordinal));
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

        // Spans and the application's own events, which the desktop runtime writes for Windows as modern .NET does for the diagnostics connection.
        var spans = (await engine.GetEventsAsync(new(id, TraceEventKind.Span))).Items;
        var order = Assert.Single(spans, s => s.Title == "PlaceOrder");
        var load = Assert.Single(spans, s => s.Title == "LoadCustomer");
        var save = Assert.Single(spans, s => s.Title == "SaveOrder");
        Assert.Equal((order.EventId, order.EventId, -1), (load.ParentEventId, save.ParentEventId, order.ParentEventId));
        Assert.InRange(load.DurationMs, 35, 150);
        Assert.InRange(save.DurationMs, 75, 250);
        Assert.Equal("WpfStudio.TraceWorkload · db.table=Customers", load.Detail);
        Assert.Contains((await engine.GetEventAsync(new(id, order.EventId))).Properties, p => p is { Name: "order.id", Value: "4711" });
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
        Assert.Contains(timeline.Lanes[0].States, s => s == (byte)TraceThreadState.Lock);
        Assert.True(timeline.Cpu.Max() > 0.5, $"The busiest moment used {timeline.Cpu.Max():N2} processors.");
        var flame = await engine.GetFlameGraphAsync(new(id, new(UserCodeOnly: true)));
        Assert.Contains(flame.Frames, f => f.Method == "WpfStudio.TraceWorkload.Orders.Checkout(int)");

        // The recording is an ordinary .etl file: a copy opens as the same trace, with nobody saying which process it is of.
        Assert.Contains("not an EventPipe recording", (await Assert.ThrowsAsync<ArgumentException>(() => engine.ExportAsync(new(id, Path.Combine(_directory, "copy", "run.nettrace"), "nettrace")))).Message);
        string copy = await engine.ExportAsync(new(id, Path.Combine(_directory, "copy", "run.etl")));
        var reopened = await engine.OpenTraceAsync(copy);
        Assert.Equal((summary.ProcessId, summary.SampleCount), (reopened.ProcessId, reopened.SampleCount));
        var comparison = await engine.CompareAsync(new(id, reopened.SessionId, new(UserCodeOnly: true)));
        Assert.Equal(comparison.BaselineTotal, comparison.Total, 3);
        string speedscope = await engine.ExportAsync(new(id, Path.Combine(_directory, "run.speedscope.json"), "speedscope"));
        using (var document = JsonDocument.Parse(await File.ReadAllTextAsync(speedscope)))
        {
            Assert.Contains(document.RootElement.GetProperty("shared").GetProperty("frames").EnumerateArray(), f => f.GetProperty("name").GetString() == "WpfStudio.TraceWorkload.Orders.Hash(int)");
            var profile = document.RootElement.GetProperty("profiles").EnumerateArray().First(p => p.GetProperty("name").GetString()!.StartsWith("Main thread", StringComparison.Ordinal));
            Assert.Equal(profile.GetProperty("samples").GetArrayLength(), profile.GetProperty("weights").GetArrayLength());
            Assert.True(profile.GetProperty("endValue").GetDouble() > 500);
        }

        // Recording leaves the process as it was: it does the next round, and can be recorded again.
        Assert.False(fixture.Process.HasExited);
        await fixture.CommandAsync("cpu");
    }

    [Fact]
    public async Task StartingAFrameworkProgramRecordsItsFirstMoments()
    {
        if (!CanRecord()) return;
        await using var engine = new TraceProfilerEngine();
        var started = await engine.StartRecordingAsync(new(_directory, Launch: new(TraceWorkloadProcess.FrameworkProgram, ["--startup-work", "--once"]), Options: new(Allocations: false, Spans: false)));
        Assert.EndsWith(".etl", started.Path, StringComparison.Ordinal);
        // The program runs one round and ends by itself; the recording notices.
        var status = await WaitForAsync(() => engine.GetRecordingStatusAsync(started.RecordingId), s => s.TargetExited, seconds: 60);
        Assert.True(status.BytesWritten > 0);
        // A program that has ended described its methods on its way out; stopping asks it nothing and does not wait for it.
        var clock = Stopwatch.StartNew();
        var summary = await engine.StopRecordingAsync(started.RecordingId);
        output.WriteLine($"Stopping and reading took {clock.Elapsed.TotalSeconds:N1} s; the file is {new FileInfo(summary.Source).Length / 1048576.0:N1} MB.");
        output.WriteLine(await DescribeAsync(engine, summary));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(90), $"Stopping took {clock.Elapsed.TotalSeconds:N0} s.");
        Assert.Equal("WpfStudio.TraceWorkload", summary.ProcessName);
        Assert.Equal(started.ProcessId, summary.ProcessId);
        Assert.StartsWith(".NET Framework", summary.Runtime, StringComparison.Ordinal);
        Assert.True(summary.IsComplete, string.Join(" ", summary.Limits));
        Assert.Equal([Path.GetFileName(summary.Source)], Directory.GetFiles(_directory).Select(Path.GetFileName));
        var spots = await engine.GetHotSpotsAsync(new(summary.SessionId, new(UserCodeOnly: true), Sort: "inclusive"));
        // Warm runs before Main prints anything: only a recording that began with the process can contain it.
        Assert.InRange(Assert.Single(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Startup.Warm(int)").Inclusive, 100, 400);
        Assert.Contains(spots.Items, s => s.Method == "WpfStudio.TraceWorkload.Orders.Checkout(int)");
        // Informational runtime events carry no allocation samples, and spans were not asked for.
        Assert.Equal((0, 0), (summary.Totals.AllocationSamples, summary.Totals.SpanCount));
        Assert.Equal(25, summary.Totals.ExceptionCount);
        Assert.DoesNotContain(TraceEventSession.GetActiveSessionNames(), name => name.StartsWith("WpfStudio-Trace-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancellingAFrameworkRecordingDeletesItsFilesAndLeavesTheProcessRunning()
    {
        if (!CanRecord()) return;
        using var fixture = await TraceWorkloadProcess.StartAsync(framework: true);
        await using var engine = new TraceProfilerEngine();
        var started = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id));
        Assert.True(File.Exists(started.Path));
        await fixture.CommandAsync("cpu");
        await engine.CancelRecordingAsync(started.RecordingId);
        Assert.Empty(Directory.GetFiles(_directory));
        Assert.DoesNotContain(TraceEventSession.GetActiveSessionNames(), name => name.StartsWith("WpfStudio-Trace-", StringComparison.Ordinal));
        await engine.CancelRecordingAsync(started.RecordingId);
        // The process is untouched and can be recorded again, this time without samples: the runtime's events alone.
        var again = await engine.StartRecordingAsync(new(_directory, fixture.Process.Id, Options: new(SampleCpu: false)));
        await fixture.CommandAsync("run");
        var summary = await engine.StopRecordingAsync(again.RecordingId);
        output.WriteLine(await DescribeAsync(engine, summary));
        Assert.Equal(0, summary.SampleCount);
        Assert.Equal(25, summary.Totals.ExceptionCount);
        Assert.Contains((await engine.GetHotSpotsAsync(new(summary.SessionId, new(Metric: TraceMetric.Allocations, UserCodeOnly: true)))).Items, s => s.Method == "WpfStudio.TraceWorkload.Catalog.LoadImages(int)");
        Assert.False(fixture.Process.HasExited);
    }

    [Fact]
    public async Task WithoutAdministratorRightsAFrameworkProcessIsListedAndRefusedWithTheReason()
    {
        // The other half of the picture, for a developer who runs the tests from an ordinary prompt.
        if (!OperatingSystem.IsWindows() || EtwTraceRecorder.CanRecord) return;
        using var fixture = await TraceWorkloadProcess.StartAsync(framework: true);
        await using var engine = new TraceProfilerEngine();
        Assert.Contains(await engine.GetTraceableProcessesAsync(), p => p.Id == fixture.Process.Id && p.RuntimeHint == TraceProfilerEngine.FrameworkHint + TraceProfilerEngine.NeedsAdministratorHint);
        Assert.Equal(EtwTraceRecorder.NeedsAdministrator, (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, fixture.Process.Id)))).Message);
        Assert.Equal(EtwTraceRecorder.NeedsAdministrator, (await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartRecordingAsync(new(_directory, Launch: new(TraceWorkloadProcess.FrameworkProgram, ["--once"]))))).Message);
        Assert.Empty(await engine.GetRecordingsAsync());
    }

    [Fact]
    public async Task AWindowsEventTraceIsReadOnWindowsOnlyAndAFileThatIsNotOneIsRefused()
    {
        await using var engine = new TraceProfilerEngine();
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "notes.etl");
        await File.WriteAllTextAsync(path, "this is not a trace");
        if (OperatingSystem.IsWindows()) Assert.Contains("not a readable .etl", (await Assert.ThrowsAsync<InvalidDataException>(() => engine.OpenTraceAsync(path))).Message);
        else Assert.Contains("only Windows can read one", (await Assert.ThrowsAsync<PlatformNotSupportedException>(() => engine.OpenTraceAsync(path))).Message);
        await Assert.ThrowsAsync<FileNotFoundException>(() => engine.OpenTraceAsync(Path.Combine(_directory, "missing.etl")));
        Assert.Empty(await engine.GetOpenTracesAsync());
    }

    [Fact]
    public void AProgramForTheDesktopRuntimeIsToldFromOneForModernDotNet()
    {
        // A .NET Framework program is a managed .exe. A modern .NET program is a managed .dll, which a native host starts.
        Assert.True(EtwTraceRecorder.IsFrameworkExecutable(TraceWorkloadProcess.FrameworkProgram));
        Assert.False(EtwTraceRecorder.IsFrameworkExecutable(TraceWorkloadProcess.Assembly));
        Assert.False(EtwTraceRecorder.IsFrameworkExecutable(Path.Combine(_directory, "missing.exe")));
        Directory.CreateDirectory(_directory);
        string text = Path.Combine(_directory, "notes.exe");
        File.WriteAllText(text, "this is not a program");
        Assert.False(EtwTraceRecorder.IsFrameworkExecutable(text));
        if (Environment.ProcessPath is string host && host.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) Assert.False(EtwTraceRecorder.IsFrameworkExecutable(host));
    }

    /// <summary>What the recording holds, in the test's output: a failed assertion on a build machine is read from this.</summary>
    private static async Task<string> DescribeAsync(TraceProfilerEngine engine, TraceSummary summary)
    {
        var text = new StringBuilder();
        text.AppendLine($"{summary.ProcessName} ({summary.ProcessId}), {summary.Runtime}; {summary.DurationMs:N0} ms, {summary.SampleCount:N0} samples every {summary.SampleIntervalMs:N2} ms, {summary.EventCount:N0} events, {summary.LostEvents:N0} lost, complete: {summary.IsComplete}");
        foreach (string limit in summary.Limits) text.AppendLine("  limit: " + limit);
        text.AppendLine("States: " + string.Join(", ", summary.States.Select(s => $"{s.State} {s.Ms:N0}")));
        text.AppendLine($"Totals: {summary.Totals}");
        foreach (var thread in summary.Threads.Take(30))
            text.AppendLine($"  thread {thread.ThreadId} [{thread.Kind}] {thread.Name}: running {thread.RunningMs:N0}, native {thread.NativeMs:N0}, blocked {thread.BlockedMs:N0}, idle {thread.IdleMs:N0}, {thread.Samples:N0} samples");
        foreach (var states in new[] { TraceStates.Active, TraceStates.All })
        {
            var spots = await engine.GetHotSpotsAsync(new(summary.SessionId, new(States: states), Take: 40, Sort: "inclusive"));
            text.AppendLine($"Hot spots ({states}), {spots.Total:N0} {spots.Unit}:");
            foreach (var spot in spots.Items) text.AppendLine($"  {spot.Inclusive,8:N0} {spot.Self,8:N0}  {spot.Method} [{spot.Module}]{(spot.IsUserCode ? " *" : "")}");
        }
        text.AppendLine("Lock waits:");
        foreach (var wait in (await engine.GetEventsAsync(new(summary.SessionId, TraceEventKind.Contention))).Items)
            text.AppendLine($"  {wait.TimeMs,8:N1} {wait.DurationMs,7:N1} ms thread {wait.ThreadId}  {wait.Title}  {(wait.Detail.Length > 60 ? wait.Detail[..60] : wait.Detail)}");
        var events = await engine.GetEventGroupsAsync(new(summary.SessionId, Take: 60));
        text.AppendLine("Events:");
        foreach (var group in events.Items) text.AppendLine($"  {group.Kind} x{group.Count} {group.TotalMs:N0} ms  {group.Title}");
        foreach (var finding in summary.Findings) text.AppendLine($"Finding {finding.Id}: {finding.Title}");
        text.Append(Census(summary));
        return text.ToString();
    }

    /// <summary>TEMPORARY: which events the recorded process wrote, by provider and name, to see what the desktop runtime reports.</summary>
    private static string Census(TraceSummary summary)
    {
        if (!OperatingSystem.IsWindows()) return "";
        string index = Path.Combine(Path.GetTempPath(), "wpfstudio-census-" + Guid.NewGuid().ToString("N") + ".etlx");
        var text = new StringBuilder("Census:\n");
        try
        {
            Microsoft.Diagnostics.Tracing.Etlx.TraceLog.CreateFromEventTraceLogFile(summary.Source, index, new() { ContinueOnError = true, ShouldResolveSymbols = static _ => false, ConversionLog = TextWriter.Null });
            using var log = new Microsoft.Diagnostics.Tracing.Etlx.TraceLog(index);
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var firsts = new List<string>();
            var ends = new Dictionary<int, double>();
            var ours = new HashSet<int>();
            var wakes = new List<(double Time, int By, int Woken, int Process, int WokenProcess)>();
            var lives = new List<string>();
            var switches = new List<(double Time, string Text)>();
            var running = new Dictionary<int, int>();
            int readies = 0;
            foreach (var data in log.Events)
            {
                if (data is Microsoft.Diagnostics.Tracing.Parsers.Kernel.DispatcherReadyThreadTraceData ready)
                {
                    readies++;
                    if (ready.AwakenedProcessID == summary.ProcessId || ours.Contains(ready.AwakenedThreadID))
                        wakes.Add((data.TimeStampRelativeMSec, running.GetValueOrDefault(data.ProcessorNumber, -1), ready.AwakenedThreadID, data.ProcessorNumber, ready.AwakenedProcessID));
                    continue;
                }
                if (data is Microsoft.Diagnostics.Tracing.Parsers.Kernel.CSwitchTraceData change)
                {
                    running[data.ProcessorNumber] = data.ThreadID;
                    if (ours.Contains(change.OldThreadID) || ours.Contains(data.ThreadID) || data.ProcessID == summary.ProcessId)
                        switches.Add((data.TimeStampRelativeMSec, $"processor {data.ProcessorNumber}: thread {change.OldThreadID} out ({change.OldThreadState}, {change.OldThreadWaitReason}), thread {data.ThreadID} in (process {data.ProcessID})"));
                }
                if (data.ProcessID != summary.ProcessId) continue;
                if (data.ThreadID > 0) ours.Add(data.ThreadID);
                if (data is Microsoft.Diagnostics.Tracing.Parsers.Kernel.ThreadTraceData life)
                {
                    lives.Add($"    {data.TimeStampRelativeMSec:N4} {data.EventName} thread {data.ThreadID} (payload {life.ThreadID}, parent {life.ParentThreadID})");
                    if (data.Opcode == Microsoft.Diagnostics.Tracing.TraceEventOpcode.Stop) ends[data.ThreadID] = data.TimeStampRelativeMSec;
                }
                string key = data.ProviderName + " | " + data.EventName;
                counts[key] = counts.GetValueOrDefault(key) + 1;
                bool telling = data.ProviderName.Contains("DiagnosticSource", StringComparison.Ordinal) || data.EventName.Contains("Contention", StringComparison.Ordinal) || data.ProviderName == "WpfStudio-TraceWorkload";
                if (telling && counts[key] <= 3 && data.ToString() is string dump) firsts.Add($"  {data.TimeStampRelativeMSec:N1} thread {data.ThreadID}: {dump[..Math.Min(dump.Length, 1500)]}");
            }
            foreach (var (key, count) in counts) text.AppendLine($"  {count,7:N0}  {key}");
            foreach (string first in firsts) text.AppendLine(first);
            text.AppendLine("  Threads of the process:");
            foreach (string life in lives) text.AppendLine(life);
            text.AppendLine($"  {readies:N0} wakes in the recording, {wakes.Count:N0} of the process's threads; those within 2 ms of a thread's end:");
            foreach (var (time, by, woken, processor, _) in wakes)
                if (ends.Values.Any(end => Math.Abs(time - end) < 2))
                    text.AppendLine($"    {time:N4} processor {processor}: thread {by} woke {woken}{(ends.TryGetValue(by, out double ended) ? $"; the waker said it was ending at {ended:N4}" : "")}");
            text.AppendLine("  Switches of the process's threads within 2 ms of a thread's end:");
            foreach (var (time, line) in switches)
                if (ends.Values.Any(end => Math.Abs(time - end) < 2)) text.AppendLine($"    {time:N4} {line}");
        }
        catch (Exception ex) { text.AppendLine("  " + ex); }
        finally { File.Delete(index); }
        return text.ToString();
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
