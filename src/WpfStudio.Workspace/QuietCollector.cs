using System.Diagnostics;
using WpfStudio.Contracts.Diagnostics;

namespace WpfStudio.Workspace;

/// <summary>
/// Gives memory back once the worker has nothing to do. Opening a solution leaves far more garbage than it keeps, and the server
/// collector, which is there for speed, holds on to all of it until more is allocated: with nobody typing, for good. A collection
/// stops every request for a moment, so it waits until none has come for a while, and until there is something to gain.
/// </summary>
public sealed class QuietCollector : IDisposable
{
    internal const int QuietChecks = 4;
    internal const long WorthCollecting = 512L * 1024 * 1024;
    internal static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    // The worker's own housekeeping takes less than this between two checks, and answering a request more.
    internal static readonly TimeSpan QuietProcessorTime = TimeSpan.FromMilliseconds(200);
    private readonly PerfMonitor _perf;
    private readonly Func<(TimeSpan Processor, long Allocated)> _read;
    private readonly Action _collect;
    private Timer? _timer;
    private TimeSpan _processor;
    private long _collectedAt;
    private int _quiet;

    public QuietCollector(PerfMonitor perf)
        : this(perf, () => (Environment.CpuUsage.TotalTime, GC.GetTotalAllocatedBytes()), () => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true))
    {
    }

    internal QuietCollector(PerfMonitor perf, Func<(TimeSpan Processor, long Allocated)> read, Action collect)
    {
        _perf = perf;
        _read = read;
        _collect = collect;
    }

    public void Start() => _timer ??= new Timer(_ => Check(), null, CheckEvery, CheckEvery);

    internal void Check()
    {
        var (processor, allocated) = _read();
        bool isQuiet = processor - _processor < QuietProcessorTime;
        _processor = processor;
        _quiet = isQuiet ? _quiet + 1 : 0;
        if (_quiet < QuietChecks || allocated - _collectedAt < WorthCollecting) return;

        long before = Environment.WorkingSet, started = Stopwatch.GetTimestamp();
        _collect();
        _perf.RecordSince(PerfAreas.Worker, "memory given back while idle", started, $"{before / 1048576:N0} to {Environment.WorkingSet / 1048576:N0} MB");
        (processor, allocated) = _read();
        _processor = processor;
        _collectedAt = allocated;
        _quiet = 0;
    }

    public void Dispose() => _timer?.Dispose();
}
