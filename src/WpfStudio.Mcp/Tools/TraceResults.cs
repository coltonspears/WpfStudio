using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Mcp.Tools;

// What the tracing tools answer with. These are shaped for a model to read: rounded numbers, percentages instead of
// fractions, the ids the next call needs, and nothing a view would draw but a reader cannot use.

/// <param name="Runtime">".NET" or ".NET Framework", with a note when recording it needs something the IDE does not have now.</param>
public sealed record ProcessRow(int ProcessId, string Name, DateTimeOffset StartedAt, double WorkingSetMb, string Runtime);

public sealed record ProcessList(IReadOnlyList<ProcessRow> Processes, string Note);

public sealed record CounterRow(string Name, string Unit, double Value);

/// <param name="TraceFileMb">How much has been written so far.</param>
/// <param name="ProcessExited">The recorded process ended; stop the recording to read what it wrote.</param>
/// <param name="Counters">The runtime's latest counters (CPU, heap size, thread pool, exceptions per second), once it published some.</param>
public sealed record RecordingRow(string RecordingId, int ProcessId, string Process, DateTimeOffset StartedAt, double ElapsedSeconds, double TraceFileMb,
    bool ProcessExited, string TracePath, IReadOnlyList<CounterRow>? Counters = null, string? Warning = null);

public sealed record OpenTraceRow(string SessionId, string Process, int ProcessId, DateTimeOffset StartedAt, double DurationMs, int Samples, string TracePath);

public sealed record TraceList(IReadOnlyList<RecordingRow> Recordings, IReadOnlyList<OpenTraceRow> Traces, string? Note = null);

public sealed record StateTime(TraceThreadState State, double Ms);

public sealed record ThreadRow(int ThreadId, string Name, string Kind, double RunningMs, double NativeMs, double BlockedMs, double IdleMs);

public sealed record RuntimeEvents(int GcCount, double GcPauseMs, double LongestGcPauseMs, int Gen2Count, int Exceptions, int LockContentions, double LockContentionMs,
    int JitMethods, double JitMs, double AllocatedMb, int Spans, int CustomEvents, int UiFreezes, double LongestUiFreezeMs);

public sealed record ModuleRow(string Module, double SelfMs, bool UserCode);

public sealed record HotPathRow(int NodeId, int FrameId, string Method, double TotalMs, double SelfMs, double Percent);

/// <summary>Where to look for a finding's cause. The ids go into trace_method, trace_event and the time filters.</summary>
public sealed record EvidenceRow(string Label, string Detail, double Value, double? StartMs = null, double? EndMs = null, int? ThreadId = null, int? FrameId = null, int? EventId = null);

public sealed record FindingRow(string Id, string Severity, string Category, string Title, string Summary, string Guidance, IReadOnlyList<EvidenceRow> Evidence);

/// <param name="Complete">False when the process ended before the runtime named its methods; some frames then read "unknown code".</param>
/// <param name="TimeByState">Thread time by what the threads were doing, summed over all threads.</param>
/// <param name="Threads">The busiest threads. <paramref name="ThreadCount"/> counts them all.</param>
/// <param name="HotPath">From the root, the heaviest child at each level while it holds at least half of its parent.</param>
/// <param name="Findings">Automatic observations, most severe first. Start here.</param>
/// <param name="Limits">What this trace cannot show.</param>
public sealed record TraceOverview(string SessionId, string Process, int ProcessId, string Runtime, string TracePath, DateTimeOffset StartedAt, double DurationMs,
    int Samples, double SampleIntervalMs, bool Complete, IReadOnlyList<StateTime> TimeByState, IReadOnlyList<ThreadRow> Threads, int ThreadCount, RuntimeEvents Events,
    IReadOnlyList<ModuleRow> Modules, IReadOnlyList<HotPathRow> HotPath, IReadOnlyList<FindingRow> Findings, IReadOnlyList<string> Limits, IReadOnlyList<string> Counters);

/// <param name="Depth">0 for the children of the requested root.</param>
/// <param name="Total">The method and everything it called, in the result's unit.</param>
/// <param name="Self">The method's own code only.</param>
/// <param name="Percent">Total as a share of the whole filtered trace.</param>
/// <param name="Children">How many callees it has, shown or not. Pass <paramref name="NodeId"/> as rootNodeId to expand it.</param>
public sealed record CallTreeRow(int NodeId, int FrameId, int Depth, string Method, double Total, double Self, double Percent, int Children);

/// <param name="Unit">ms, bytes or count.</param>
/// <param name="Total">The whole filtered trace, which percentages refer to.</param>
/// <param name="Truncated">Some nodes were left out by depth, minPercent or maxNodes.</param>
public sealed record CallTreeResult(string Unit, double Total, IReadOnlyList<CallTreeRow> Nodes, bool Truncated, string? Note = null);

public sealed record HotSpotRow(int FrameId, string Method, string Module, double Self, double SelfPercent, double Total, double TotalPercent, bool UserCode);

/// <param name="MethodCount">Methods that match, of which <paramref name="Methods"/> are the first.</param>
public sealed record HotSpotResult(string Unit, double Total, int MethodCount, IReadOnlyList<HotSpotRow> Methods);

/// <param name="Value">How much of the method's total flowed through this caller, or into this callee.</param>
public sealed record MethodEdgeRow(int FrameId, string Method, double Value, double Percent);

public sealed record MethodThreadRow(int ThreadId, string Name, double Value);

public sealed record MethodResult(int FrameId, string Method, string Module, bool UserCode, string Unit, double Self, double Total, double PercentOfTrace,
    IReadOnlyList<MethodEdgeRow> Callers, IReadOnlyList<MethodEdgeRow> Callees, IReadOnlyList<MethodThreadRow> Threads);

/// <param name="States">One character per bucket, the state that took most of it: R running, N native code, W waiting, L lock, S sleep, O I/O, T blocked on a task, '.' idle, ' ' no samples.</param>
public sealed record TimelineThreadRow(int ThreadId, string Name, string Kind, double ActiveMs, string States);

public sealed record TimelineEventRow(int EventId, TraceEventKind Kind, double TimeMs, double DurationMs, int ThreadId, string Title);

public sealed record CounterSummaryRow(string Name, string Unit, double Min, double Average, double Max);

/// <param name="BucketMs">The width of one character of a thread's states, and of one entry of <paramref name="CpuCores"/>.</param>
/// <param name="CpuCores">Cores busy running managed code, per bucket (1.0 is one core).</param>
/// <param name="Events">The longest events in the window; instants (exceptions) are counted in <paramref name="EventCounts"/> only.</param>
public sealed record TimelineResult(double StartMs, double EndMs, double BucketMs, string Legend, IReadOnlyList<double> CpuCores, IReadOnlyList<TimelineThreadRow> Threads,
    int HiddenThreads, IReadOnlyDictionary<string, int> EventCounts, IReadOnlyList<TimelineEventRow> Events, IReadOnlyList<CounterSummaryRow> Counters);

/// <param name="Value">Bytes, for an allocation sample.</param>
/// <param name="ParentEventId">The span this span ran inside.</param>
public sealed record EventRow(int EventId, TraceEventKind Kind, double TimeMs, double DurationMs, int ThreadId, string Title, string? Detail = null, double? Value = null, int? ParentEventId = null);

/// <param name="Total">Events that match; <paramref name="Events"/> is one page of them.</param>
/// <param name="NextOffset">Pass as offset for the next page. Absent on the last page.</param>
public sealed record EventPage(int Total, double TotalDurationMs, IReadOnlyList<EventRow> Events, int? NextOffset = null);

/// <param name="Value">Bytes summed, for allocation samples.</param>
/// <param name="LongestEventId">Pass to trace_event for the stack and properties of the worst case.</param>
public sealed record EventGroupRow(string Title, TraceEventKind Kind, int Count, double TotalMs, double AverageMs, double P95Ms, double MaxMs, int LongestEventId, double? Value = null);

public sealed record EventGroupResult(int GroupCount, IReadOnlyList<EventGroupRow> Groups);

/// <param name="Stack">Where it happened, innermost frame first.</param>
public sealed record EventResult(EventRow Event, IReadOnlyDictionary<string, string> Properties, IReadOnlyList<string> Stack, bool StackTruncated = false);

/// <param name="SelfDelta">Self minus baseline self. Positive means slower (or more) than the baseline.</param>
public sealed record MethodDeltaRow(string Method, string Module, double BaselineSelf, double Self, double SelfDelta, double BaselineTotal, double Total, double TotalDelta, int? FrameId = null);

/// <param name="Methods">Ordered by how much their self value changed.</param>
public sealed record CompareResult(string Unit, double BaselineTotal, double Total, double DeltaPercent, double BaselineDurationMs, double DurationMs, IReadOnlyList<MethodDeltaRow> Methods, string Note);

public sealed record ExportResult(string Path, string Format, double SizeMb, string? OpenWith = null);

public sealed record Done(string Message);

/// <summary>Which thread time counts when the metric is time.</summary>
public enum TraceTimeScope
{
    /// <summary>Running managed code. Measured by sampling.</summary>
    Cpu,
    /// <summary>Running managed code or inside a native call.</summary>
    Active,
    /// <summary>Not running: waiting on a lock, a handle, a task, I/O, or sleeping.</summary>
    Blocked,
    /// <summary>Everything except idle threads waiting for work.</summary>
    Wall,
}

public enum HotSpotOrder { Self, Total }

public enum EventOrder { Time, Duration, Value }

public enum EventGroupOrder { TotalDuration, Count, Value }

public enum TraceExportFormat { Speedscope, Recording }
