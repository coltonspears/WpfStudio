using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using WpfStudio.Contracts.Profiling;
using TraceLog = Microsoft.Diagnostics.Tracing.Etlx.TraceLog;

namespace WpfStudio.Profiling.Tracing;

/// <summary>
/// What is particular to a Windows event trace. It holds every process of the machine, and its samples come from the
/// kernel: a processor sample about every millisecond for each thread that is running, and a context switch whenever
/// a thread gets or loses a processor. Together they account for all of a thread's time.
/// </summary>
internal static partial class TraceFileReader
{
    private static TraceProcess EtwProcess(TraceLog log, int? processId)
    {
        if (processId is int id && log.Processes.LastProcessWithID(id) is { } recorded) return recorded;
        // This profiler asks one process for its runtime's events, so in its recordings one process has managed
        // modules. A recording another tool made of the whole machine has several: the busiest is the one shown.
        return log.Processes.Where(p => p.LoadedModules.Any(m => m is TraceManagedModule)).OrderByDescending(p => p.CPUMSec).ThenByDescending(p => p.Threads.Count()).FirstOrDefault()
            ?? throw new InvalidDataException("The recording has no .NET process in it: no process reported a managed module. Record with this profiler, or with the .NET runtime's events turned on.");
    }

    /// <summary>".NET Framework" for a process that runs the desktop runtime; null leaves the name to the shared framework directory.</summary>
    private static string? EtwRuntimeName(TraceProcess process, string version)
    {
        string? file = null;
        bool desktop = false;
        foreach (var module in process.LoadedModules)
        {
            string name = module.ModuleFile?.Name ?? "";
            if (name.Equals("coreclr", StringComparison.OrdinalIgnoreCase)) return null;
            if (!name.Equals("clr", StringComparison.OrdinalIgnoreCase) && !name.Equals("mscorwks", StringComparison.OrdinalIgnoreCase)) continue;
            desktop = true;
            file ??= module.ModuleFile?.ProductVersion is { Length: > 0 } product ? product : module.ModuleFile?.FileVersion;
        }
        return desktop ? DesktopRuntimeName(file, version) : null;
    }

    /// <summary>
    /// The release people know a desktop runtime by. Since 4.6 the runtime's file carries it (4.8.4718.0); every
    /// release from 4.0 to 4.5.2 says 4.0.30319, as the runtime does of itself in all of them.
    /// </summary>
    internal static string DesktopRuntimeName(string? fileVersion, string runtimeVersion)
    {
        string number = (fileVersion ?? "").Trim();
        int space = number.IndexOf(' ');
        if (space > 0) number = number[..space];
        if (Version.TryParse(number, out var file) && (file.Major > 4 || (file.Major == 4 && file.Minor >= 6))) return $".NET Framework {file.Major}.{file.Minor} ({number})";
        if (!Version.TryParse(number, out var runtime) && !Version.TryParse(runtimeVersion.TrimStart('V', 'v', ' '), out runtime)) return ".NET Framework";
        return runtime.Major switch { 4 => ".NET Framework 4", 2 => ".NET Framework 2.0 to 3.5", _ => ".NET Framework" };
    }

    private const double ShortestLockWaitMs = 1;
    private const string NamedLockWait = "The runtime did not report this wait: Windows measured it, and its frames say it was for a lock.";
    private const string ShapedLockWait = "The runtime did not report this wait: Windows measured it. It was taken for a lock by where the thread waited: inside the runtime, called straight from this method, and woken by a thread that went on running. Waiting for one of the runtime's own locks looks the same, as when another thread runs a static constructor this one needs.";

    private sealed class EtwEvents(TraceModelBuilder builder, StackMapper stacks, int processId, double sampleMs)
    {
        private readonly EtwThreadTime _time = new(builder);
        private readonly HashSet<int> _threads = [];
        /// <summary>The thread that last got each processor, of whatever process.</summary>
        private readonly Dictionary<int, int> _running = [];
        private readonly double _sampleMs = sampleMs > 0 ? sampleMs : 1;

        /// <summary>Takes what the kernel logged, and returns true for an event of the recorded process that the runtime or the application wrote.</summary>
        public bool Accept(TraceEvent data, double time)
        {
            if (data is CSwitchTraceData change)
            {
                // The event belongs to the thread that gets the processor. The thread that loses it is in the payload,
                // and is one of ours only if an earlier event said so.
                int old = change.OldThreadID;
                _running[data.ProcessorNumber] = data.ThreadID;
                if ((int)change.OldThreadState == EtwThreadTime.Terminated) _time.TakenDown(old);
                if (old != 0 && _threads.Contains(old)) _time.SwitchedOut(old, time, (int)change.OldThreadState == EtwThreadTime.Waiting, (int)change.OldThreadWaitReason);
                if (data.ProcessID == processId && data.ThreadID != 0)
                {
                    _threads.Add(data.ThreadID);
                    int node = stacks.Node(data.CallStackIndex());
                    _time.SwitchedIn(data.ThreadID, time, node, stacks.HasManaged(node));
                }
                return false;
            }
            if (data is DispatcherReadyThreadTraceData ready)
            {
                // Windows logs a wake on the processor of the thread that does the waking, and does not say which
                // thread that is: it is the one that last got that processor, of whatever process.
                if (_threads.Contains(ready.AwakenedThreadID))
                    _time.Readied(ready.AwakenedThreadID, data.ThreadID > 0 ? data.ThreadID : _running.GetValueOrDefault(data.ProcessorNumber, -1));
                return false;
            }
            if (data.ProcessID != processId) return false;
            if (data is SampledProfileTraceData sample)
            {
                // A sample taken while the processor served an interrupt says nothing about the thread it interrupted.
                if (sample.NonProcess || data.ThreadID == 0) return false;
                _threads.Add(data.ThreadID);
                _time.Ran(data.ThreadID);
                int node = stacks.Node(data.CallStackIndex());
                builder.AddSample(time, data.ThreadID, node, stacks.LeafIsManaged(node) ? TraceThreadState.Running : TraceThreadState.Native, _sampleMs * Math.Max(1, sample.Count));
                return false;
            }
            if (data is ThreadTraceData thread)
            {
                int id = data.ThreadID;
                if (data.Opcode == TraceEventOpcode.Stop)
                {
                    _threads.Remove(id);
                    _time.Ended(id);
                }
                else if (data.Opcode != TraceEventOpcode.DataCollectionStop)
                {
                    if (data.Opcode == TraceEventOpcode.Start) _time.Started(id, time);
                    _threads.Add(id);
                    builder.NameThread(id, thread.ThreadName ?? "");
                }
                return false;
            }
            return data.ProviderGuid != Microsoft.Diagnostics.Tracing.Parsers.KernelTraceEventParser.ProviderGuid;
        }

        public void Contending(int threadId, bool waiting) => _time.Contending(threadId, waiting);

        public void Paused(double startMs, double endMs) => _time.Paused(startMs, endMs);

        /// <summary>
        /// Adds the waits to the model. A wait for a lock that the runtime reported no event for gets one here, so that
        /// it is listed, counted and found like the others; one too short to matter is left as time in its thread.
        /// </summary>
        public void Complete()
        {
            builder.Measured = true;
            builder.SampleIntervalMs = _sampleMs;
            foreach (var (thread, start, end, stack, kind) in _time.Complete())
                if (end - start >= ShortestLockWaitMs)
                    builder.AddEvent(new(TraceEventKind.Contention, start, end - start, thread, stack, "Lock taken in " + stacks.CallSite(stack), kind == EtwThreadTime.LockWait.Shaped ? ShapedLockWait : NamedLockWait));
        }
    }
}
