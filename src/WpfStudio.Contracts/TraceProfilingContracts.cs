namespace WpfStudio.Contracts.Profiling;

/// <summary>
/// What a sampled thread was doing. In a recording of modern .NET, <see cref="Running"/> is measured: the runtime
/// reported the thread inside managed code, and every other state is inferred from the innermost frames of a sample
/// taken outside managed code. In a Windows event trace, which is how a .NET Framework process is recorded, time on a
/// processor and time off it are both measured, and the frames say only what kind of wait it was.
/// </summary>
public enum TraceThreadState
{
    /// <summary>Executing managed code.</summary>
    Running = 0,
    /// <summary>Outside managed code with no recognized wait: native or runtime code, or a wait this build does not know.</summary>
    Native = 1,
    /// <summary>Blocked on a wait handle, monitor wait, semaphore or join.</summary>
    Waiting = 2,
    /// <summary>Waiting to enter a lock another thread holds.</summary>
    Lock = 3,
    Sleep = 4,
    /// <summary>Blocked in a synchronous read, write, connect or poll.</summary>
    Io = 5,
    /// <summary>Blocked on a task (<c>Wait</c>, <c>Result</c>, <c>GetAwaiter().GetResult()</c>).</summary>
    BlockedOnTask = 6,
    /// <summary>Parked with nothing to do: an empty message loop, a pool worker without work, a timer or runtime helper thread.</summary>
    Idle = 7,
}

/// <summary>A set of <see cref="TraceThreadState"/> values; bit n stands for state n.</summary>
[Flags]
public enum TraceStates
{
    None = 0,
    Running = 1 << 0,
    Native = 1 << 1,
    Waiting = 1 << 2,
    Lock = 1 << 3,
    Sleep = 1 << 4,
    Io = 1 << 5,
    BlockedOnTask = 1 << 6,
    Idle = 1 << 7,
    /// <summary>Time in managed code: the closest this trace has to CPU time.</summary>
    Cpu = Running,
    /// <summary>Managed and native code, without recognized waits.</summary>
    Active = Running | Native,
    /// <summary>Everything a thread spent on something: work and every wait, but not idling.</summary>
    Wall = Running | Native | Waiting | Lock | Sleep | Io | BlockedOnTask,
    All = Wall | Idle,
}

/// <summary>What the stacks of a call tree, hot spot list or flame graph are weighted by.</summary>
public enum TraceMetric
{
    /// <summary>Sampled time in milliseconds, limited to <see cref="TraceQueryFilter.States"/>.</summary>
    Time = 0,
    /// <summary>Bytes allocated, from the runtime's allocation samples (about one per 100 KB).</summary>
    Allocations = 1,
    /// <summary>Milliseconds spent waiting for contended locks, measured by the runtime.</summary>
    Contention = 2,
    /// <summary>Exceptions thrown.</summary>
    Exceptions = 3,
}

public enum TraceEventKind
{
    GarbageCollection = 0,
    Exception = 1,
    Contention = 2,
    Jit = 3,
    Allocation = 4,
    /// <summary>An <c>Activity</c> from an <c>ActivitySource</c>: an operation with a measured start and duration.</summary>
    Span = 5,
    /// <summary>An event of an <c>EventSource</c> the recording asked for; a Start/Stop pair becomes one event with a duration.</summary>
    Custom = 6,
    ThreadPool = 7,
    /// <summary>A stretch during which a UI thread did not return to its message loop.</summary>
    UiFreeze = 8,
}

/// <param name="SampleCpu">Sample every managed thread's stack about once a millisecond. For a .NET Framework process
/// Windows samples the processors instead and logs each context switch, which is also what measures its waits.</param>
/// <param name="Allocations">Record the runtime's allocation samples with their stacks.</param>
/// <param name="Spans">Record activities of every <c>ActivitySource</c>. The target then creates activities it would
/// otherwise skip, so <c>HttpClient</c> adds a <c>traceparent</c> header to outgoing requests while recording.</param>
/// <param name="Providers">More <c>EventSource</c> providers, in dotnet-trace syntax: <c>Name[:Keywords[:Level[:key=value;...]]]</c>.</param>
public sealed record TraceRecordingOptions(bool SampleCpu = true, bool Allocations = true, bool Spans = true,
    IReadOnlyList<string>? Providers = null, int BufferMegabytes = 256);

public sealed record TraceLaunchRequest(string FileName, IReadOnlyList<string>? Arguments = null, string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string>? Environment = null);

/// <summary>Records a running process (<paramref name="ProcessId"/>) or starts one and records it from its first instruction (<paramref name="Launch"/>).</summary>
/// <param name="OutputDirectory">Where the recording is written: a <c>.nettrace</c> file for modern .NET, an <c>.etl</c>
/// file for a .NET Framework process, which only an administrator can record.</param>
public sealed record TraceRecordingRequest(string OutputDirectory, int? ProcessId = null, TraceLaunchRequest? Launch = null,
    TraceRecordingOptions? Options = null);

public sealed record TraceCounterValue(string Name, string DisplayName, string Unit, double Value);

/// <param name="Counters">The latest runtime counters of the target, when it publishes them.</param>
/// <param name="Error">Why recording stopped by itself, or null.</param>
public sealed record TraceRecordingStatus(string RecordingId, int ProcessId, string ProcessName, DateTimeOffset StartedAt,
    double ElapsedSeconds, long BytesWritten, bool TargetExited, string Path, IReadOnlyList<TraceCounterValue> Counters, string? Error = null);

/// <summary>Limits every stack view to part of the trace.</summary>
/// <param name="EndMs">Zero means the end of the trace.</param>
/// <param name="ThreadIds">Null or empty means every thread.</param>
/// <param name="States">Used by <see cref="TraceMetric.Time"/> only.</param>
/// <param name="UserCodeOnly">Fold framework frames into the nearest caller that is not framework code.</param>
public sealed record TraceQueryFilter(double StartMs = 0, double EndMs = 0, IReadOnlyList<int>? ThreadIds = null,
    TraceMetric Metric = TraceMetric.Time, TraceStates States = TraceStates.Active, bool UserCodeOnly = false);

public sealed record TraceFrame(int FrameId, string Method, string Module, bool IsUserCode);

public sealed record TraceStateTotal(TraceThreadState State, double Ms);

/// <param name="Kind">Main, UI, Pool, Timer, Runtime or Thread.</param>
public sealed record TraceThreadSummary(int ThreadId, string Name, string Kind, double FirstMs, double LastMs, int Samples,
    double RunningMs, double NativeMs, double BlockedMs, double IdleMs);

public sealed record TraceModuleTotal(string Module, double SelfMs, bool IsUserCode);

public sealed record TraceHotPathStep(int NodeId, int FrameId, string Method, string Module, double InclusiveMs, double SelfMs, double Share);

public sealed record TraceRuntimeTotals(int GcCount, double GcPauseMs, double LongestGcPauseMs, int Gen2Count, int ExceptionCount,
    int ContentionCount, double ContentionMs, int JitCount, double JitMs, long AllocatedBytes, int AllocationSamples,
    int SpanCount, int CustomEventCount, int UiFreezeCount, double LongestUiFreezeMs);

/// <summary>One row of a finding. The time range and frame let a view jump to the evidence.</summary>
public sealed record TraceFindingItem(string Label, string Detail, double Value, double StartMs = 0, double EndMs = 0,
    int? ThreadId = null, int? FrameId = null, int? EventId = null);

/// <summary>An automatic observation. Category is Responsiveness, Cpu, Memory, Threading, Startup or Trace; Severity is High, Medium, Low or Info.</summary>
public sealed record TraceFinding(string Id, string Category, string Severity, string Title, string Summary, string Guidance,
    double Value, IReadOnlyList<TraceFindingItem> Items);

/// <param name="IsComplete">False when the process ended before the runtime described its methods; some frames then have no name.</param>
/// <param name="Limits">What this trace cannot show, in sentences a report can quote.</param>
public sealed record TraceSummary(string SessionId, string Source, string ProcessName, int ProcessId, string CommandLine, string Runtime,
    int ProcessorCount, DateTimeOffset StartedAt, double DurationMs, int SampleCount, double SampleIntervalMs, long EventCount, long LostEvents,
    bool IsComplete, IReadOnlyList<TraceStateTotal> States, IReadOnlyList<TraceThreadSummary> Threads, TraceRuntimeTotals Totals,
    IReadOnlyList<TraceModuleTotal> Modules, IReadOnlyList<TraceHotPathStep> HotPath, IReadOnlyList<TraceFinding> Findings,
    IReadOnlyList<string> Limits, IReadOnlyList<string> CounterNames);

/// <param name="ParentNodeId">Zero is the root.</param>
/// <param name="Depth">Levels to return below the parent. Deeper levels follow only children above <paramref name="MinShare"/>.</param>
/// <param name="MinShare">Leave out children below this share of the total (0 to 1).</param>
public sealed record TraceCallTreeRequest(string SessionId, TraceQueryFilter? Filter = null, int ParentNodeId = 0, int Depth = 1,
    int MaxChildren = 50, double MinShare = 0, int MaxNodes = 400);

/// <param name="Depth">Relative to the requested parent; its children are depth 0.</param>
/// <param name="Share">Inclusive value as a share of the tree's total.</param>
public sealed record TraceCallTreeNode(int NodeId, int ParentNodeId, int FrameId, int Depth, string Method, string Module,
    double Inclusive, double Self, double Share, int ChildCount, bool IsUserCode);

/// <param name="Unit">ms, bytes or count.</param>
/// <param name="Truncated">Some children were left out by <see cref="TraceCallTreeRequest.MaxChildren"/>, MinShare or MaxNodes.</param>
public sealed record TraceCallTree(double Total, string Unit, IReadOnlyList<TraceCallTreeNode> Nodes, bool Truncated);

/// <param name="Sort">self or inclusive.</param>
public sealed record TraceHotSpotRequest(string SessionId, TraceQueryFilter? Filter = null, int Take = 100, string Sort = "self", string? Search = null);

public sealed record TraceHotSpot(int FrameId, string Method, string Module, double Self, double Inclusive, double SelfShare,
    double InclusiveShare, bool IsUserCode);

public sealed record TraceHotSpots(double Total, string Unit, int MethodCount, IReadOnlyList<TraceHotSpot> Items);

public sealed record TraceMethodRequest(string SessionId, int FrameId, TraceQueryFilter? Filter = null, int Take = 25);

/// <param name="Value">The method's inclusive value that flowed through this caller, or into this callee.</param>
public sealed record TraceMethodEdge(int FrameId, string Method, string Module, double Value, double Share, bool IsUserCode);

public sealed record TraceThreadShare(int ThreadId, string Name, double Value);

/// <summary>One method across the whole trace: who called it, what it called, and which threads ran it.</summary>
public sealed record TraceMethodDetails(TraceFrame Frame, double Total, string Unit, double Self, double Inclusive,
    IReadOnlyList<TraceMethodEdge> Callers, IReadOnlyList<TraceMethodEdge> Callees, IReadOnlyList<TraceThreadShare> Threads);

/// <param name="RootNodeId">Zero draws the whole trace; a call tree node id draws that subtree.</param>
/// <param name="MinShare">Leave out boxes narrower than this share of the root (0 to 1).</param>
public sealed record TraceFlameRequest(string SessionId, TraceQueryFilter? Filter = null, int RootNodeId = 0, int MaxNodes = 4000, double MinShare = 0.0005);

/// <param name="Start">Offset from the left edge, in the graph's unit.</param>
public sealed record TraceFlameNode(int NodeId, int FrameId, int Depth, double Start, double Value, double Self);

public sealed record TraceFlameGraph(double Total, string Unit, IReadOnlyList<TraceFlameNode> Nodes, IReadOnlyList<TraceFrame> Frames,
    int MaxDepth, bool Truncated);

public sealed record TraceTimelineRequest(string SessionId, double StartMs = 0, double EndMs = 0, int Buckets = 600, int MaxThreads = 40);

/// <param name="States">One byte per bucket: the <see cref="TraceThreadState"/> that took most of it, or 255 when the thread has no sample there.</param>
/// <param name="Activity">One byte per bucket: the share of the bucket spent running or in native code, 0 to 255.</param>
public sealed record TraceLane(int ThreadId, string Name, string Kind, byte[] States, byte[] Activity, double ActiveMs);

public sealed record TraceMarker(int EventId, TraceEventKind Kind, double TimeMs, double DurationMs, int ThreadId, string Title);

public sealed record TraceCounterPoint(double TimeMs, double Value);

public sealed record TraceCounterSeries(string Name, string DisplayName, string Unit, IReadOnlyList<TraceCounterPoint> Points);

/// <param name="Cpu">Threads running managed code per bucket, averaged (1.0 is one core busy).</param>
/// <param name="HiddenThreads">Threads left out by <see cref="TraceTimelineRequest.MaxThreads"/>; the least active go first.</param>
public sealed record TraceTimeline(double StartMs, double EndMs, double BucketMs, IReadOnlyList<TraceLane> Lanes, float[] Cpu,
    IReadOnlyList<TraceMarker> Markers, IReadOnlyList<TraceCounterSeries> Counters, int HiddenThreads);

/// <param name="Kind">Null lists every kind.</param>
/// <param name="Sort">time, duration or value.</param>
public sealed record TraceEventQuery(string SessionId, TraceEventKind? Kind = null, double StartMs = 0, double EndMs = 0,
    IReadOnlyList<int>? ThreadIds = null, string? Search = null, string Sort = "time", int Skip = 0, int Take = 200);

/// <param name="DurationMs">Zero for an instant.</param>
/// <param name="Value">Bytes for an allocation sample; otherwise zero.</param>
/// <param name="ParentEventId">The enclosing span of a span, or -1.</param>
public sealed record TraceEventRow(int EventId, TraceEventKind Kind, double TimeMs, double DurationMs, int ThreadId, string Title,
    string Detail, bool HasStack, double Value = 0, int ParentEventId = -1);

public sealed record TraceEventPage(int Total, double TotalDurationMs, IReadOnlyList<TraceEventRow> Items);

/// <summary>Events with the same title: every span named the same, every exception of one type, every lock taken at one place.</summary>
public sealed record TraceEventGroup(string Title, TraceEventKind Kind, int Count, double TotalMs, double AverageMs, double P95Ms,
    double MaxMs, double Value, int LongestEventId);

public sealed record TraceEventGroups(int Total, IReadOnlyList<TraceEventGroup> Items);

public sealed record TraceEventRequest(string SessionId, int EventId);

public sealed record TraceProperty(string Name, string Value);

/// <param name="Stack">Innermost frame first.</param>
public sealed record TraceEventDetails(TraceEventRow Event, IReadOnlyList<TraceFrame> Stack, IReadOnlyList<TraceProperty> Properties);

public sealed record TraceCompareRequest(string BaselineSessionId, string SessionId, TraceQueryFilter? Filter = null, int Take = 100);

public sealed record TraceMethodDelta(string Method, string Module, double BaselineSelf, double Self, double BaselineInclusive,
    double Inclusive, bool IsUserCode, int? BaselineFrameId, int? FrameId);

/// <summary>Methods of two traces matched by name and module, ordered by how much their self value changed.</summary>
public sealed record TraceComparison(double BaselineTotal, double Total, string Unit, double BaselineDurationMs, double DurationMs,
    IReadOnlyList<TraceMethodDelta> Methods);

/// <param name="Format">recording copies the recorded file, a <c>.nettrace</c> or an <c>.etl</c>, and nettrace or etl do
/// the same for a trace of that kind; speedscope writes the sampled stacks as a speedscope JSON file.</param>
public sealed record TraceExportRequest(string SessionId, string Path, string Format = "recording");

/// <summary>One open trace, as much as a list of them needs.</summary>
public sealed record TraceSessionInfo(string SessionId, string Source, string ProcessName, int ProcessId, DateTimeOffset StartedAt, double DurationMs, int SampleCount);

public enum TraceChangeKind
{
    RecordingStarted,
    /// <summary>Stopped or cancelled. A stopped recording is followed by <see cref="TraceOpened"/>.</summary>
    RecordingEnded,
    TraceOpened,
    TraceClosed,
    /// <summary>The analyzing process was lost: every recording and open trace went with it. Trace files stay on disk.</summary>
    Reset
}

/// <param name="Id">The recording id or the session id; empty for <see cref="TraceChangeKind.Reset"/>.</param>
public sealed record TraceChange(TraceChangeKind Kind, string Id, TraceRecordingStatus? Recording = null, TraceSummary? Trace = null);

/// <summary>
/// The application's one profiler. Everything that records or reads traces, the workbench and the tools offered to
/// agents alike, goes through it, so each sees what the others started, and is told when that changes.
/// </summary>
public interface ISharedTraceProfiler : ITraceProfiler
{
    /// <summary>Raised on a thread-pool thread after a recording or an open trace came or went.</summary>
    event EventHandler<TraceChange>? Changed;
}

/// <summary>
/// Records and analyzes performance traces of .NET processes: modern .NET over its diagnostics connection, and .NET
/// Framework with Windows event tracing. A recording becomes a session when it stops; a session keeps the whole trace
/// in the analyzing process and answers bounded questions about it.
/// </summary>
public interface ITraceProfiler
{
    /// <summary>The .NET processes of this user that can be recorded: those that accept a diagnostics connection, and those that run on .NET Framework.</summary>
    Task<IReadOnlyList<ProfileProcess>> GetTraceableProcessesAsync(CancellationToken cancellationToken = default);
    Task<TraceRecordingStatus> StartRecordingAsync(TraceRecordingRequest request, CancellationToken cancellationToken = default);
    Task<TraceRecordingStatus> GetRecordingStatusAsync(string recordingId, CancellationToken cancellationToken = default);
    /// <summary>Stops recording, reads the trace and opens it as a session.</summary>
    Task<TraceSummary> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default);
    /// <summary>Stops recording and deletes the trace file.</summary>
    Task CancelRecordingAsync(string recordingId, CancellationToken cancellationToken = default);
    /// <summary>The recordings that are running, oldest first.</summary>
    Task<IReadOnlyList<TraceRecordingStatus>> GetRecordingsAsync(CancellationToken cancellationToken = default);
    /// <summary>The open traces, in the order they were opened.</summary>
    Task<IReadOnlyList<TraceSessionInfo>> GetOpenTracesAsync(CancellationToken cancellationToken = default);
    Task<TraceSummary> OpenTraceAsync(string path, CancellationToken cancellationToken = default);
    Task<TraceSummary> GetSummaryAsync(string sessionId, CancellationToken cancellationToken = default);
    Task CloseTraceAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<TraceCallTree> GetCallTreeAsync(TraceCallTreeRequest request, CancellationToken cancellationToken = default);
    Task<TraceHotSpots> GetHotSpotsAsync(TraceHotSpotRequest request, CancellationToken cancellationToken = default);
    Task<TraceMethodDetails> GetMethodAsync(TraceMethodRequest request, CancellationToken cancellationToken = default);
    Task<TraceFlameGraph> GetFlameGraphAsync(TraceFlameRequest request, CancellationToken cancellationToken = default);
    Task<TraceTimeline> GetTimelineAsync(TraceTimelineRequest request, CancellationToken cancellationToken = default);
    Task<TraceEventPage> GetEventsAsync(TraceEventQuery query, CancellationToken cancellationToken = default);
    Task<TraceEventGroups> GetEventGroupsAsync(TraceEventQuery query, CancellationToken cancellationToken = default);
    Task<TraceEventDetails> GetEventAsync(TraceEventRequest request, CancellationToken cancellationToken = default);
    Task<TraceComparison> CompareAsync(TraceCompareRequest request, CancellationToken cancellationToken = default);
    /// <summary>Writes the session to <see cref="TraceExportRequest.Path"/> and returns the full path.</summary>
    Task<string> ExportAsync(TraceExportRequest request, CancellationToken cancellationToken = default);
}
