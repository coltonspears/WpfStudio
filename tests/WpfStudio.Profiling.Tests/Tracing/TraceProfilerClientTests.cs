using System.Diagnostics;
using WpfStudio.Contracts.Profiling;
using WpfStudio.Hosting.Profiling;

namespace WpfStudio.Profiling.Tests.Tracing;

/// <summary>The application's profiler client against the worker process it starts, over the real pipe.</summary>
public sealed class TraceProfilerClientTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfstudio-trace-client-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException) { }
    }

    [Fact]
    public async Task EveryQuestionCrossesTheWorkerBoundaryAndListenersHearEachChange()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var client = new TraceProfilerClient(WorkerPath);
        var changes = new List<TraceChange>();
        client.Changed += (_, change) =>
        {
            lock (changes) changes.Add(change);
        };
        Assert.Null(client.WorkerProcessId);
        var processes = await client.GetTraceableProcessesAsync();
        Assert.Contains(processes, p => p.Id == fixture.Process.Id);
        int worker = Assert.NotNull(client.WorkerProcessId);
        Assert.DoesNotContain(processes, p => p.Id == worker);

        var started = await client.StartRecordingAsync(new(_directory, fixture.Process.Id, Options: new(Providers: ["WpfStudio-TraceWorkload"])));
        Assert.Equal(started.RecordingId, Assert.Single(await client.GetRecordingsAsync()).RecordingId);
        await fixture.CommandAsync("run");
        Assert.True((await client.GetRecordingStatusAsync(started.RecordingId)).BytesWritten > 0);
        var summary = await client.StopRecordingAsync(started.RecordingId);
        Assert.Empty(await client.GetRecordingsAsync());
        var open = Assert.Single(await client.GetOpenTracesAsync());
        Assert.Equal((summary.SessionId, summary.Source, summary.SampleCount, "WpfStudio.TraceWorkload"), (open.SessionId, open.Source, open.SampleCount, open.ProcessName));
        string id = summary.SessionId;

        Assert.Equal(summary.SampleCount, (await client.GetSummaryAsync(id)).SampleCount);
        Assert.Equal(TraceThreadState.Running, summary.States[0].State);
        var filter = new TraceQueryFilter(States: TraceStates.Wall, UserCodeOnly: true);
        var tree = await client.GetCallTreeAsync(new(id, filter, Depth: 4));
        Assert.Contains(tree.Nodes, n => n.Method == "WpfStudio.TraceWorkload.Orders.Checkout(int)");
        var spots = await client.GetHotSpotsAsync(new(id, filter, Search: "Hash"));
        var hash = Assert.Single(spots.Items);
        Assert.Contains((await client.GetMethodAsync(new(id, hash.FrameId, filter))).Callers, c => c.Method == "WpfStudio.TraceWorkload.Orders.PriceOrder(int)");
        var flame = await client.GetFlameGraphAsync(new(id, filter));
        Assert.True(flame.Nodes.Count > 5 && flame.Total > 0);
        var timeline = await client.GetTimelineAsync(new(id, Buckets: 120));
        Assert.Equal(120, timeline.Lanes[0].States.Length);
        Assert.Equal(120, timeline.Cpu.Length);
        Assert.Contains(timeline.Lanes[0].States, s => s == (byte)TraceThreadState.Running);
        var spans = await client.GetEventsAsync(new(id, TraceEventKind.Span, Search: "PlaceOrder"));
        var order = Assert.Single(spans.Items);
        Assert.Contains((await client.GetEventAsync(new(id, order.EventId))).Properties, p => p is { Name: "order.id", Value: "4711" });
        Assert.Contains((await client.GetEventGroupsAsync(new(id, TraceEventKind.Exception))).Items, g => g is { Title: "System.InvalidOperationException", Count: 25 });
        Assert.Equal(0, (await client.CompareAsync(new(id, id, filter))).Methods.Sum(m => Math.Abs(m.Self - m.BaselineSelf)), 3);
        string export = await client.ExportAsync(new(id, Path.Combine(_directory, "run.speedscope.json"), "speedscope"));
        Assert.True(new FileInfo(export).Length > 1000);

        // The worker's errors arrive as the kind of error they were, with the engine's own words.
        Assert.Contains("not an export format", (await Assert.ThrowsAsync<ArgumentException>(() => client.ExportAsync(new(id, export, "pdf")))).Message);
        Assert.Contains("no open trace 'nope'", (await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetSummaryAsync("nope"))).Message);
        await Assert.ThrowsAsync<FileNotFoundException>(() => client.OpenTraceAsync(Path.Combine(_directory, "missing.nettrace")));
        await File.WriteAllTextAsync(Path.Combine(_directory, "notes.nettrace"), "not a trace");
        await Assert.ThrowsAsync<InvalidDataException>(() => client.OpenTraceAsync(Path.Combine(_directory, "notes.nettrace")));
        using (var cancelled = new CancellationTokenSource())
        {
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetSummaryAsync(id, cancelled.Token));
        }

        var second = await client.OpenTraceAsync(summary.Source);
        await client.CloseTraceAsync(id);
        Assert.Equal(second.SessionId, Assert.Single(await client.GetOpenTracesAsync()).SessionId);
        var cancelledRecording = await client.StartRecordingAsync(new(_directory, fixture.Process.Id));
        await client.CancelRecordingAsync(cancelledRecording.RecordingId);
        lock (changes)
            Assert.Equal(
                [(TraceChangeKind.RecordingStarted, started.RecordingId), (TraceChangeKind.RecordingEnded, started.RecordingId), (TraceChangeKind.TraceOpened, id), (TraceChangeKind.TraceOpened, second.SessionId),
                    (TraceChangeKind.TraceClosed, id), (TraceChangeKind.RecordingStarted, cancelledRecording.RecordingId), (TraceChangeKind.RecordingEnded, cancelledRecording.RecordingId)],
                changes.Select(c => (c.Kind, c.Id)));
        Assert.Equal(worker, client.WorkerProcessId);
    }

    [Fact]
    public async Task ALostWorkerIsReplacedAndTheRecordedProcessKeepsRunning()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        await using var client = new TraceProfilerClient(WorkerPath);
        var reset = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Changed += (_, change) =>
        {
            if (change.Kind == TraceChangeKind.Reset) reset.TrySetResult();
        };
        var recording = await client.StartRecordingAsync(new(_directory, fixture.Process.Id));
        int first = Assert.NotNull(client.WorkerProcessId);
        using (var worker = Process.GetProcessById(first))
        {
            worker.Kill();
            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        }
        await reset.Task.WaitAsync(TimeSpan.FromSeconds(20));

        // The next call starts a new worker, which knows nothing of what the old one held.
        Assert.Empty(await client.GetRecordingsAsync());
        Assert.NotEqual(first, Assert.NotNull(client.WorkerProcessId));
        Assert.Contains("no open recording", (await Assert.ThrowsAsync<InvalidOperationException>(() => client.StopRecordingAsync(recording.RecordingId))).Message);
        // Losing the profiler mid-recording costs the recorded process nothing: it still works, and can be recorded again.
        await fixture.CommandAsync("cpu");
        var again = await client.StartRecordingAsync(new(_directory, fixture.Process.Id));
        await fixture.CommandAsync("cpu");
        Assert.True((await client.StopRecordingAsync(again.RecordingId)).SampleCount > 50);
    }

    [Fact]
    public async Task ClosingTheClientEndsTheWorkerAndItsRecordings()
    {
        using var fixture = await TraceWorkloadProcess.StartAsync();
        var client = new TraceProfilerClient(WorkerPath);
        var recording = await client.StartRecordingAsync(new(_directory, fixture.Process.Id));
        using var worker = Process.GetProcessById(Assert.NotNull(client.WorkerProcessId));
        await client.DisposeAsync();
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetRecordingsAsync());
        await client.DisposeAsync();
        // The worker closed the recording's file on its way out, and the process it recorded is untouched.
        using (File.Open(recording.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        await fixture.CommandAsync("cpu");
    }

    [Fact]
    public async Task AMissingWorkerIsReportedAsSuch()
    {
        await using var client = new TraceProfilerClient(Path.Combine(_directory, "WpfStudio.ProfilingHost.dll"));
        Assert.Contains("profiling worker is missing", (await Assert.ThrowsAsync<FileNotFoundException>(() => client.GetRecordingsAsync())).Message);
    }

    // WPFSTUDIO_TEST_PROFILING_HOST names a published worker to run these against, as WPFSTUDIO_TEST_WORKSPACE_HOST does for the language worker.
    private static string WorkerPath => Environment.GetEnvironmentVariable("WPFSTUDIO_TEST_PROFILING_HOST") is { Length: > 0 } published ? published
        : Path.Combine(TraceWorkloadProcess.Root, "src", "WpfStudio.ProfilingHost", "bin", TraceWorkloadProcess.Configuration, "net10.0", "WpfStudio.ProfilingHost.dll");
}
