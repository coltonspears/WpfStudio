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
        bool desktop = false;
        foreach (var module in process.LoadedModules)
        {
            string name = module.ModuleFile?.Name ?? "";
            if (name.Equals("coreclr", StringComparison.OrdinalIgnoreCase)) return null;
            if (name.Equals("clr", StringComparison.OrdinalIgnoreCase) || name.Equals("mscorwks", StringComparison.OrdinalIgnoreCase)) desktop = true;
        }
        if (!desktop) return null;
        string number = version.TrimStart('V', 'v', ' ');
        return number.Length == 0 ? ".NET Framework" : ".NET Framework (runtime " + number + ")";
    }

    private sealed class EtwEvents(TraceModelBuilder builder, StackMapper stacks, int processId, double sampleMs)
    {
        private readonly EtwThreadTime _time = new(builder);
        private readonly HashSet<int> _threads = [];
        private readonly double _sampleMs = sampleMs > 0 ? sampleMs : 1;

        /// <summary>Takes what the kernel logged, and returns true for an event of the recorded process that the runtime or the application wrote.</summary>
        public bool Accept(TraceEvent data, double time)
        {
            if (data is CSwitchTraceData change)
            {
                // The event belongs to the thread that gets the processor. The thread that loses it is in the payload,
                // and is one of ours only if an earlier event said so.
                int old = change.OldThreadID;
                if (old != 0 && _threads.Contains(old)) _time.SwitchedOut(old, time, (int)change.OldThreadState == EtwThreadTime.Waiting, (int)change.OldThreadWaitReason);
                if (data.ProcessID == processId && data.ThreadID != 0)
                {
                    _threads.Add(data.ThreadID);
                    int node = stacks.Node(data.CallStackIndex());
                    _time.SwitchedIn(data.ThreadID, time, node, stacks.HasManaged(node));
                }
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
                if (data.Opcode == TraceEventOpcode.Stop) { _threads.Remove(id); _time.Ended(id); }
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

        public void Contending(int threadId) => _time.Contending(threadId);

        public (double StartMs, double EndMs, int Stack)? Contended(int threadId, double time) => _time.Contended(threadId, time);

        public void Complete()
        {
            builder.Measured = true;
            builder.SampleIntervalMs = _sampleMs;
            _time.Complete();
        }
    }
}
