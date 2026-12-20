using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// A trace profiler that answers from one small made-up trace and remembers what it was asked. The trace is a
/// two-second run in which <c>Shop.Orders.Hash(int)</c> under <c>Shop.Program.Main(string[])</c> takes the time.
/// </summary>
internal sealed class FakeTraceProfiler : ISharedTraceProfiler
{
    public const int MainFrame = 1, HashFrame = 2;
    private readonly Dictionary<string, TraceSummary> _open = [];
    private readonly Dictionary<string, TraceRecordingStatus> _recordings = [];
    private int _next;

    public event EventHandler<TraceChange>? Changed;
    public List<ProfileProcess> Processes { get; } = [new(4242, "Shop", 0, 64 << 20, ".NET 10.0")];
    public List<string> OpenedPaths { get; } = [];
    public List<string> Closed { get; } = [];
    public List<TraceRecordingRequest> Started { get; } = [];
    public List<TraceHotSpotRequest> HotSpotRequests { get; } = [];
    public List<TraceCallTreeRequest> CallTreeRequests { get; } = [];
    public List<TraceFlameRequest> FlameRequests { get; } = [];
    public List<TraceTimelineRequest> TimelineRequests { get; } = [];
    public List<TraceEventQuery> EventQueries { get; } = [];
    public List<TraceCompareRequest> Comparisons { get; } = [];
    public List<TraceExportRequest> Exports { get; } = [];
    /// <summary>Thrown by the next call that opens or stops, once.</summary>
    public Exception? Failure { get; set; }

    public void Raise(TraceChange change) => Changed?.Invoke(this, change);

    public TraceSummary Summary(string source, string? session = null) => new(session ?? "trace-" + ++_next, source, "Shop", 4242, "Shop.exe", ".NET 10.0", 8,
        new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), 2000, 4000, 1, 4100, 0, true,
        [new(TraceThreadState.Running, 1500), new(TraceThreadState.Lock, 300)],
        [new(1, "Main thread", "Main", 0, 2000, 3600, 1500, 0, 300, 200), new(7, "Pool worker 1", "ThreadPool", 400, 1900, 400, 100, 0, 0, 1400)],
        new(GcCount: 2, GcPauseMs: 12, LongestGcPauseMs: 9, Gen2Count: 1, ExceptionCount: 3, ContentionCount: 1, ContentionMs: 300, JitCount: 40, JitMs: 25,
            AllocatedBytes: 8 << 20, AllocationSamples: 80, SpanCount: 2, CustomEventCount: 0, UiFreezeCount: 0, LongestUiFreezeMs: 0),
        [new("Shop", 1400, true), new("System.Private.CoreLib", 200, false)],
        [new(1, MainFrame, "Shop.Program.Main(string[])", "Shop", 1600, 10, 1), new(2, HashFrame, "Shop.Orders.Hash(int)", "Shop", 1400, 1400, 0.875)],
        [new("contention", "Threading", "Medium", "Threads waited 300 ms for locks", "One place had to wait.", "Shorten what runs while the lock is held.", 300,
            [new("Lock taken in Inventory.WaitForStock", "1 waits", 300, StartMs: 900, EndMs: 1200, ThreadId: 1, FrameId: HashFrame, EventId: 5)])],
        [], []);

    private T Fail<T>(Func<T> otherwise)
    {
        if (Failure is not { } failure) return otherwise();
        Failure = null;
        throw failure;
    }

    public Task<IReadOnlyList<ProfileProcess>> GetTraceableProcessesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ProfileProcess>>([.. Processes]);

    public Task<TraceRecordingStatus> StartRecordingAsync(TraceRecordingRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Fail(() =>
    {
        Started.Add(request);
        var status = new TraceRecordingStatus("recording-" + ++_next, request.ProcessId ?? 5150, "Shop", DateTimeOffset.UtcNow, 0, 0, false, Path.Combine(request.OutputDirectory, "Shop.nettrace"), []);
        _recordings[status.RecordingId] = status;
        return status;
    }));

    public Task<TraceRecordingStatus> GetRecordingStatusAsync(string recordingId, CancellationToken cancellationToken = default) => Task.FromResult(_recordings[recordingId]);

    public Task<TraceSummary> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default) => Task.FromResult(Fail(() =>
    {
        if (!_recordings.Remove(recordingId, out var recording)) throw new InvalidOperationException("There is no such recording.");
        var summary = Summary(recording.Path);
        _open[summary.SessionId] = summary;
        return summary;
    }));

    public Task CancelRecordingAsync(string recordingId, CancellationToken cancellationToken = default)
    {
        _recordings.Remove(recordingId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TraceRecordingStatus>> GetRecordingsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TraceRecordingStatus>>([.. _recordings.Values]);

    public Task<IReadOnlyList<TraceSessionInfo>> GetOpenTracesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TraceSessionInfo>>([.. _open.Values.Select(s => new TraceSessionInfo(s.SessionId, s.Source, s.ProcessName, s.ProcessId, s.StartedAt, s.DurationMs, s.SampleCount))]);

    public Task<TraceSummary> OpenTraceAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(Fail(() =>
    {
        OpenedPaths.Add(path);
        var summary = Summary(path);
        _open[summary.SessionId] = summary;
        return summary;
    }));

    /// <summary>A trace that something other than the workbench opened, as an agent's tool call does.</summary>
    public TraceSummary OpenElsewhere(string path)
    {
        var summary = Summary(path);
        _open[summary.SessionId] = summary;
        return summary;
    }

    public Task<TraceSummary> GetSummaryAsync(string sessionId, CancellationToken cancellationToken = default) =>
        _open.TryGetValue(sessionId, out var summary) ? Task.FromResult(summary) : Task.FromException<TraceSummary>(new InvalidOperationException("There is no open trace " + sessionId));

    public Task CloseTraceAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        Closed.Add(sessionId);
        _open.Remove(sessionId);
        return Task.CompletedTask;
    }

    public Task<TraceCallTree> GetCallTreeAsync(TraceCallTreeRequest request, CancellationToken cancellationToken = default)
    {
        CallTreeRequests.Add(request);
        TraceCallTreeNode[] nodes = request.ParentNodeId switch
        {
            0 => [new(1, 0, MainFrame, 0, "Shop.Program.Main(string[])", "Shop", 1600, 10, 1, 2, true)],
            1 => [new(2, 1, HashFrame, 0, "Shop.Orders.Hash(int)", "Shop", 1400, 1400, 0.875, 0, true), new(3, 1, 3, 0, "System.Console.WriteLine(string)", "System.Console", 190, 190, 0.12, 0, false)],
            _ => [],
        };
        return Task.FromResult(new TraceCallTree(1600, "ms", nodes, false));
    }

    public Task<TraceHotSpots> GetHotSpotsAsync(TraceHotSpotRequest request, CancellationToken cancellationToken = default)
    {
        HotSpotRequests.Add(request);
        TraceHotSpot[] all = [new(HashFrame, "Shop.Orders.Hash(int)", "Shop", 1400, 1400, 0.875, 0.875, true), new(MainFrame, "Shop.Program.Main(string[])", "Shop", 10, 1600, 0.006, 1, true)];
        var items = request.Search is { Length: > 0 } search ? [.. all.Where(spot => spot.Method.Contains(search, StringComparison.OrdinalIgnoreCase))] : all;
        return Task.FromResult(new TraceHotSpots(1600, "ms", items.Length, [.. items.Take(request.Take)]));
    }

    public Task<TraceMethodDetails> GetMethodAsync(TraceMethodRequest request, CancellationToken cancellationToken = default) => Task.FromResult(request.FrameId == HashFrame
        ? new TraceMethodDetails(new(HashFrame, "Shop.Orders.Hash(int)", "Shop", true), 1600, "ms", 1400, 1400, [new(MainFrame, "Shop.Program.Main(string[])", "Shop", 1400, 1, true)], [], [new(1, "Main thread", 1400)])
        : new TraceMethodDetails(new(MainFrame, "Shop.Program.Main(string[])", "Shop", true), 1600, "ms", 10, 1600, [], [new(HashFrame, "Shop.Orders.Hash(int)", "Shop", 1400, 0.875, true)], [new(1, "Main thread", 1600)]));

    public Task<TraceFlameGraph> GetFlameGraphAsync(TraceFlameRequest request, CancellationToken cancellationToken = default)
    {
        FlameRequests.Add(request);
        return Task.FromResult(new TraceFlameGraph(1600, "ms", [new(1, MainFrame, 0, 0, 1600, 10), new(2, HashFrame, 1, 0, 1400, 1400)],
            [new(MainFrame, "Shop.Program.Main(string[])", "Shop", true), new(HashFrame, "Shop.Orders.Hash(int)", "Shop", true)], 2, false));
    }

    public Task<TraceTimeline> GetTimelineAsync(TraceTimelineRequest request, CancellationToken cancellationToken = default)
    {
        TimelineRequests.Add(request);
        double end = request.EndMs > request.StartMs ? request.EndMs : 2000;
        return Task.FromResult(new TraceTimeline(request.StartMs, end, (end - request.StartMs) / 4, [new(1, "Main thread", "Main", [0, 0, 3, 0], [255, 255, 0, 200], 1500)], [1, 1, 0, 0.8f],
            [new(5, TraceEventKind.Contention, 900, 300, 1, "Lock taken in Inventory.WaitForStock")], [], 0));
    }

    public Task<TraceEventPage> GetEventsAsync(TraceEventQuery query, CancellationToken cancellationToken = default)
    {
        EventQueries.Add(query);
        return Task.FromResult(new TraceEventPage(2, 310, [new(5, TraceEventKind.Contention, 900, 300, 1, "Lock taken in Inventory.WaitForStock", "Held by thread 7.", true),
            new(6, TraceEventKind.Exception, 1300, 0, 1, "System.InvalidOperationException", "Out of stock", true)]));
    }

    public Task<TraceEventGroups> GetEventGroupsAsync(TraceEventQuery query, CancellationToken cancellationToken = default)
    {
        EventQueries.Add(query);
        return Task.FromResult(new TraceEventGroups(2, [new("Lock taken in Inventory.WaitForStock", TraceEventKind.Contention, 1, 300, 300, 300, 300, 0, 5),
            new("System.Byte[]", TraceEventKind.Allocation, 4, 0, 0, 0, 0, 400_000, 9)]));
    }

    public Task<TraceEventDetails> GetEventAsync(TraceEventRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new TraceEventDetails(
        new(request.EventId, TraceEventKind.Contention, 900, 300, 1, "Lock taken in Inventory.WaitForStock", "Held by thread 7.", true),
        [new(HashFrame, "Shop.Orders.Hash(int)", "Shop", true), new(MainFrame, "Shop.Program.Main(string[])", "Shop", true)], [new("Owner", "Thread 7")]));

    public Task<TraceComparison> CompareAsync(TraceCompareRequest request, CancellationToken cancellationToken = default)
    {
        Comparisons.Add(request);
        return Task.FromResult(new TraceComparison(1000, 1600, "ms", 1800, 2000, [new("Shop.Orders.Hash(int)", "Shop", 800, 1400, 800, 1400, true, HashFrame, HashFrame)]));
    }

    public Task<string> ExportAsync(TraceExportRequest request, CancellationToken cancellationToken = default)
    {
        Exports.Add(request);
        return Task.FromResult(request.Path);
    }
}
