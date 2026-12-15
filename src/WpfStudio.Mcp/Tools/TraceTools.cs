using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Mcp.Tools;

/// <summary>The performance profiler's tools: record a .NET process, then ask where its time went.</summary>
public sealed class TracingToolProvider(ITraceProfiler profiler) : IMcpToolProvider
{
    public string Id => "tracing";
    public string Title => "Performance profiler";
    public string Summary => "Record .NET processes and read the traces: call trees, hot spots, timelines, GC pauses, locks, exceptions and spans.";
    public string Instructions =>
        """
        Use these to find where a .NET program spends its time, and why.

        A typical investigation:
        1. Get a trace. trace_list shows what the user already recorded or opened in the IDE. Otherwise trace_list_processes, trace_start, have the slow scenario exercised, then trace_stop. To measure startup, give trace_start a program instead of a process id.
        2. Read the overview that trace_stop, trace_open and trace_summary return. Its findings name UI freezes, GC pauses, lock contention, blocking on tasks, exception storms and dominant methods, and their evidence carries the ids the other tools take.
        3. Drill down. trace_hot_spots: which methods the time is in. trace_call_tree: who spent it, top-down. trace_method: one method's callers and callees. trace_timeline: when it happened, to choose startMs and endMs. trace_events and trace_event_groups: exact durations of collections, locks, exceptions and spans.

        Reading the numbers:
        - Stack samples are taken about once a millisecond per thread, so times from the stack tools are estimates; a few milliseconds are noise. Events (collections, lock waits, spans) carry exact durations.
        - `time` chooses which thread time counts: cpu is running managed code; active (the default) adds native calls; blocked is waiting on locks, handles, tasks, I/O or sleep; wall is all of these. For a modern .NET process only cpu is measured and the waiting states are inferred from the innermost frames. For a .NET Framework process Windows measured both: the processor samples and the length of every wait.
        - userCodeOnly, on by default, folds framework frames into the application method that called them, so a method's self value includes the framework work it caused. Turn it off to see inside the framework.
        - .NET 5 and later processes are recorded through their runtime's diagnostics connection, into a .nettrace file. .NET Framework 4 and later processes are recorded with Windows event tracing, into an .etl file, which works only while WpfStudio runs as administrator: trace_list_processes says which runtime a process has and whether it can be recorded now, and a refused trace_start says why. Only the user can restart WpfStudio as administrator.
        - A .NET Framework trace answers every tool the same way. It also shows native code, as one frame per module (`[native code in clr.dll]`), and threads that never run managed code. The overview's limits say what each kind of trace cannot show.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new TraceTools(profiler, options));
}

internal sealed class TraceTools(ITraceProfiler profiler, StudioMcpOptions options)
{
    private const string Legend = "R running, N native code, W waiting, L lock, S sleep, O I/O, T blocked on a task, . idle, space no samples";
    private const string StateLetters = "RNWLSOT.";

    [McpServerTool(Name = "trace_list_processes", Title = "List recordable .NET processes", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the running .NET processes on this machine that trace_start can record, each with its runtime: .NET (5 and later, of the current user) or .NET Framework (4 and later). A .NET Framework process can be recorded only while WpfStudio runs as administrator; its runtime says so when it does not. A modern .NET process started with DOTNET_EnableDiagnostics=0 does not appear.")]
    public async Task<ProcessList> ListProcesses(CancellationToken cancellationToken)
    {
        var processes = await profiler.GetTraceableProcessesAsync(cancellationToken).ConfigureAwait(false);
        return new([.. processes.Select(p => new ProcessRow(p.Id, p.Name, Second(new DateTimeOffset(p.StartTimeUtcTicks, TimeSpan.Zero)), Math.Round(p.WorkingSetBytes / 1048576.0, 1), p.RuntimeHint))],
            processes.Count == 0 ? "No recordable .NET process is running. Start the application first, or pass its program to trace_start to record it from its first instruction." : "Pass a processId to trace_start.");
    }

    [McpServerTool(Name = "trace_start", Title = "Start recording a trace", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Starts recording a performance trace: stack samples of every managed thread about once a millisecond, plus garbage collections, exceptions, lock contention, JIT, and optionally allocations and Activity spans. Give either processId (attach to a running process; it is not paused and keeps running when recording stops) or program (start it under the profiler so the trace covers startup). The recording runs until trace_stop. Overhead is a few percent; allocation sampling adds a little more. A .NET Framework process or program is recorded with Windows event tracing instead, which is refused with the reason unless WpfStudio runs as administrator; while it records, Windows samples every process of the machine, so its file is tens of megabytes even for a few seconds.")]
    public async Task<RecordingRow> Start(
        [Description("The process to attach to, from trace_list_processes. Omit when giving program.")] int? processId = null,
        [Description("Full path of a program to start and record from its first instruction: an .exe (modern .NET or .NET Framework), or a .dll that is run with dotnet. Needs 'Allow starting programs' in WpfStudio's settings.")] string? program = null,
        [Description("Command-line arguments for program.")] string[]? arguments = null,
        [Description("Working directory for program. Defaults to the program's own folder.")] string? workingDirectory = null,
        [Description("Sample allocations with their stacks, for the allocations metric and allocation events.")] bool allocations = true,
        [Description("Record System.Diagnostics.Activity spans of every ActivitySource: operations with exact start and duration (HTTP requests, database commands, the application's own). While recording, the application creates activities it would otherwise skip, so HttpClient adds a traceparent header to its requests.")] bool spans = true,
        [Description("More EventSource providers to record, in dotnet-trace syntax: Name[:Keywords[:Level]]. Their events appear with kind custom.")] string[]? providers = null,
        CancellationToken cancellationToken = default)
    {
        if (processId is null == string.IsNullOrWhiteSpace(program)) throw new McpException("Give exactly one of processId (a running process, from trace_list_processes) or program (a path to start).");
        TraceLaunchRequest? launch = null;
        if (program is not null)
        {
            if (!options.Allows(McpAccess.Launch))
                throw new McpException("Starting programs is turned off. The user can allow it in WpfStudio under Settings > Agents (MCP) > Allow starting programs. Without it, ask the user to start the application and attach with processId; startup itself cannot be recorded that way.");
            string path = Path.GetFullPath(program);
            if (!File.Exists(path)) throw new McpException($"There is no file at {path}. Give the full path of the built .exe or .dll; studio_get_workspace lists each project's output.");
            launch = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? new("dotnet", [path, .. arguments ?? []], workingDirectory ?? Path.GetDirectoryName(path))
                : new(path, arguments, workingDirectory);
        }
        var status = await profiler.StartRecordingAsync(new(options.TraceDirectory, processId, launch, new(Allocations: allocations, Spans: spans, Providers: providers)), cancellationToken).ConfigureAwait(false);
        return Recording(status);
    }

    [McpServerTool(Name = "trace_list", Title = "List recordings and open traces", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the recordings that are running and the traces that are open for analysis, including those the user started or opened in the IDE. Use it to find a sessionId or recordingId when you do not have one.")]
    public async Task<TraceList> List(CancellationToken cancellationToken)
    {
        var recordings = await profiler.GetRecordingsAsync(cancellationToken).ConfigureAwait(false);
        var traces = await profiler.GetOpenTracesAsync(cancellationToken).ConfigureAwait(false);
        return new([.. recordings.Select(Recording)],
            [.. traces.Select(t => new OpenTraceRow(t.SessionId, t.ProcessName, t.ProcessId, Second(t.StartedAt), Ms(t.DurationMs), t.SampleCount, t.Source))],
            recordings.Count + traces.Count == 0 ? "Nothing is being recorded and no trace is open. Start with trace_list_processes and trace_start, or trace_open for a .nettrace or .etl file." : null);
    }

    [McpServerTool(Name = "trace_status", Title = "Check a recording", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reports how a running recording is doing: how long it has run, how much it has written, whether the recorded process is still alive, and the runtime's latest counters (CPU, heap size, thread pool queue, exceptions per second). A .NET Framework process has no such counters; for it these are what Windows knows: CPU, working set, threads and handles.")]
    public async Task<RecordingRow> Status([Description("From trace_start or trace_list.")] string recordingId, CancellationToken cancellationToken) =>
        Recording(await profiler.GetRecordingStatusAsync(recordingId, cancellationToken).ConfigureAwait(false));

    [McpServerTool(Name = "trace_stop", Title = "Stop recording and analyze", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Stops a recording, reads the trace and opens it for analysis. Returns the same overview as trace_summary, with the sessionId every analysis tool takes. The recorded process keeps running. Stopping takes a few seconds, longer for long recordings: the runtime first describes every method it compiled.")]
    public async Task<TraceOverview> Stop(
        [Description("From trace_start or trace_list.")] string recordingId,
        [Description("Keep recording this many seconds before stopping, or until the recorded process exits, whichever comes first. Use it to record a fixed stretch, or to record a started program to its end. At most 600.")] int waitSeconds = 0,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (waitSeconds is < 0 or > 600) throw new McpException("waitSeconds must be between 0 and 600.");
        var deadline = DateTime.UtcNow.AddSeconds(waitSeconds);
        while (DateTime.UtcNow < deadline)
        {
            var status = await profiler.GetRecordingStatusAsync(recordingId, cancellationToken).ConfigureAwait(false);
            if (status.TargetExited) break;
            progress?.Report(new() { Progress = (float)Math.Min(waitSeconds, status.ElapsedSeconds), Total = waitSeconds, Message = $"Recording {status.ProcessName}: {(deadline - DateTime.UtcNow).TotalSeconds:N0} s left" });
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(1, Math.Max(0.05, (deadline - DateTime.UtcNow).TotalSeconds))), cancellationToken).ConfigureAwait(false);
        }
        var summary = await WithProgress(profiler.StopRecordingAsync(recordingId, cancellationToken), progress, "Stopping and reading the trace", cancellationToken).ConfigureAwait(false);
        return Overview(summary);
    }

    [McpServerTool(Name = "trace_discard", Title = "Discard a recording", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Stops a recording and deletes its trace file without analyzing it. The recorded process keeps running. Use trace_stop instead to keep the trace.")]
    public async Task<Done> Discard([Description("From trace_start or trace_list.")] string recordingId, CancellationToken cancellationToken)
    {
        await profiler.CancelRecordingAsync(recordingId, cancellationToken).ConfigureAwait(false);
        return new("The recording was stopped and its file deleted.");
    }

    [McpServerTool(Name = "trace_open", Title = "Open a trace file", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Opens a trace file for analysis: a .nettrace file (recorded earlier here for modern .NET, or by dotnet-trace) or an .etl file (recorded earlier here for .NET Framework, or by PerfView with the .NET runtime's events; it shows the busiest .NET process in it). Returns the same overview as trace_summary. At most eight traces are open at a time; trace_close frees one.")]
    public async Task<TraceOverview> Open([Description("Full path of a .nettrace or .etl file.")] string path, IProgress<ProgressNotificationValue>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!path.EndsWith(".nettrace", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".etl", StringComparison.OrdinalIgnoreCase))
            throw new McpException("Only .nettrace and .etl files can be opened. Record one with trace_start, with 'dotnet-trace collect' or with PerfView.");
        return Overview(await WithProgress(profiler.OpenTraceAsync(Path.GetFullPath(path), cancellationToken), progress, "Reading the trace", cancellationToken).ConfigureAwait(false));
    }

    [McpServerTool(Name = "trace_close", Title = "Close a trace", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Closes an open trace and frees the memory it holds. The trace file stays on disk and can be opened again. The user sees the trace close in the IDE too, so close only traces you opened or recorded.")]
    public async Task<Done> Close([Description("From trace_list, trace_stop or trace_open.")] string sessionId, CancellationToken cancellationToken)
    {
        await profiler.CloseTraceAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return new("The trace is closed. Its file is still on disk.");
    }

    [McpServerTool(Name = "trace_summary", Title = "Overview of a trace", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The overview of an open trace: duration, thread time by state, the busiest threads, counts and totals of collections, exceptions, lock waits and JIT, the hottest path, and findings: automatic observations ordered by severity, each with evidence that points at a time range, thread, method (frameId) or event (eventId). Read this first, then drill into what the findings name.")]
    public async Task<TraceOverview> Summary([Description("From trace_list, trace_stop or trace_open.")] string sessionId, CancellationToken cancellationToken) =>
        Overview(await profiler.GetSummaryAsync(sessionId, cancellationToken).ConfigureAwait(false));

    [McpServerTool(Name = "trace_call_tree", Title = "Call tree", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The top-down call tree: for each method, the value of itself plus everything it called (total), and of its own code (self). Nodes come as a flat list in tree order with a depth. Use it to see which code path is responsible; expand a node by passing its nodeId as rootNodeId. Node ids are valid for the same sessionId, userCodeOnly and nothing else.")]
    public async Task<CallTreeResult> CallTree(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("What to add up: time in ms, allocations in bytes, contention in ms spent waiting for locks, or exceptions as a count.")] TraceMetric metric = TraceMetric.Time,
        [Description("For the time metric: which thread time counts. cpu, active (cpu plus native calls), blocked, or wall (all but idle).")] TraceTimeScope time = TraceTimeScope.Active,
        [Description("Only this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part. Omit for the end of the trace.")] double? endMs = null,
        [Description("Only these threads, by the threadId of the overview. Omit for all.")] int[]? threadIds = null,
        [Description("Fold framework frames into the application method that called them.")] bool userCodeOnly = true,
        [Description("Start below this node instead of the root: a nodeId from an earlier result.")] int rootNodeId = 0,
        [Description("How many levels to return, 1 to 12.")] int depth = 4,
        [Description("Leave out nodes below this share of the total, in percent.")] double minPercent = 1,
        [Description("At most this many nodes, 1 to 300.")] int maxNodes = 80,
        CancellationToken cancellationToken = default)
    {
        var filter = Filter(metric, time, startMs, endMs, threadIds, userCodeOnly);
        var tree = await profiler.GetCallTreeAsync(new(sessionId, filter, rootNodeId, Math.Clamp(depth, 1, 12), 50, Math.Clamp(minPercent, 0, 100) / 100, Math.Clamp(maxNodes, 1, 300)), cancellationToken).ConfigureAwait(false);
        return new(tree.Unit, Round(tree.Total, tree.Unit),
            [.. tree.Nodes.Select(n => new CallTreeRow(n.NodeId, n.FrameId, n.Depth, n.Method, Round(n.Inclusive, tree.Unit), Round(n.Self, tree.Unit), Percent(n.Share), n.ChildCount))],
            tree.Truncated, tree.Nodes.Count == 0 ? Empty(tree.Total, metric) : tree.Truncated ? "Some nodes are left out. Pass a nodeId as rootNodeId to expand it, or lower minPercent." : null);
    }

    [McpServerTool(Name = "trace_hot_spots", Title = "Hot spots", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Methods ranked across the whole trace, wherever they were called from: by self value (their own code, the default) or by total (including what they call). A recursive method counts once. Use it to find what is expensive, then trace_method to see who calls it. search finds a method by part of its name.")]
    public async Task<HotSpotResult> HotSpots(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("What to add up: time in ms, allocations in bytes, contention in ms spent waiting for locks, or exceptions as a count.")] TraceMetric metric = TraceMetric.Time,
        [Description("For the time metric: which thread time counts. cpu, active (cpu plus native calls), blocked, or wall (all but idle).")] TraceTimeScope time = TraceTimeScope.Active,
        [Description("Only this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part. Omit for the end of the trace.")] double? endMs = null,
        [Description("Only these threads, by the threadId of the overview. Omit for all.")] int[]? threadIds = null,
        [Description("Fold framework frames into the application method that called them.")] bool userCodeOnly = true,
        [Description("Rank by self or by total.")] HotSpotOrder orderBy = HotSpotOrder.Self,
        [Description("Only methods whose name or module contains this text, ignoring case.")] string? search = null,
        [Description("At most this many methods, 1 to 200.")] int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var filter = Filter(metric, time, startMs, endMs, threadIds, userCodeOnly);
        var spots = await profiler.GetHotSpotsAsync(new(sessionId, filter, Math.Clamp(limit, 1, 200), orderBy == HotSpotOrder.Total ? "inclusive" : "self", search), cancellationToken).ConfigureAwait(false);
        return new(spots.Unit, Round(spots.Total, spots.Unit), spots.MethodCount,
            [.. spots.Items.Select(s => new HotSpotRow(s.FrameId, s.Method, s.Module, Round(s.Self, spots.Unit), Percent(s.SelfShare), Round(s.Inclusive, spots.Unit), Percent(s.InclusiveShare), s.IsUserCode))]);
    }

    [McpServerTool(Name = "trace_method", Title = "Callers and callees of a method", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("One method across the whole trace: its self and total value, which methods called it and how much flowed through each caller, what it called, and which threads ran it. Use it after trace_hot_spots to learn why an expensive method runs so often, or where its time goes. Identify the method by frameId, or by name.")]
    public async Task<MethodResult> Method(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("The method's frameId from a hot spot, call tree node or finding. Valid for this sessionId only.")] int? frameId = null,
        [Description("Instead of frameId: the method's name or part of it, such as OrderService.Checkout. It must match one method.")] string? method = null,
        [Description("What to add up: time in ms, allocations in bytes, contention in ms spent waiting for locks, or exceptions as a count.")] TraceMetric metric = TraceMetric.Time,
        [Description("For the time metric: which thread time counts. cpu, active (cpu plus native calls), blocked, or wall (all but idle).")] TraceTimeScope time = TraceTimeScope.Active,
        [Description("Only this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part. Omit for the end of the trace.")] double? endMs = null,
        [Description("Only these threads, by the threadId of the overview. Omit for all.")] int[]? threadIds = null,
        [Description("Fold framework frames into the application method that called them.")] bool userCodeOnly = true,
        [Description("At most this many callers and callees each, 1 to 50.")] int limit = 10,
        CancellationToken cancellationToken = default)
    {
        var filter = Filter(metric, time, startMs, endMs, threadIds, userCodeOnly);
        if (frameId is null)
        {
            if (string.IsNullOrWhiteSpace(method)) throw new McpException("Give frameId or method.");
            // Looked up without the time and thread filters: a method that did nothing in the window still has an answer, zero.
            var matches = (await profiler.GetHotSpotsAsync(new(sessionId, filter with { StartMs = 0, EndMs = 0, ThreadIds = null, States = TraceStates.All }, 12, "inclusive", method), cancellationToken).ConfigureAwait(false)).Items;
            var exact = matches.Where(m => NameOnly(m.Method).Equals(method, StringComparison.OrdinalIgnoreCase) || m.Method.Equals(method, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (exact.Length == 1) matches = exact;
            frameId = matches.Count switch
            {
                1 => matches[0].FrameId,
                0 => throw new McpException($"No method's name contains '{method}'{(userCodeOnly ? " among the application's methods. Framework methods are folded away; pass userCodeOnly false to reach them" : "")}. Find it with trace_hot_spots and its search."),
                _ => throw new McpException($"'{method}' matches several methods. Pass the frameId of one: " + string.Join("; ", matches.Select(m => $"{m.FrameId} = {m.Method}"))),
            };
        }
        var details = await profiler.GetMethodAsync(new(sessionId, frameId.Value, filter, Math.Clamp(limit, 1, 50)), cancellationToken).ConfigureAwait(false);
        string unit = details.Unit;
        IReadOnlyList<MethodEdgeRow> Edges(IReadOnlyList<TraceMethodEdge> edges) => [.. edges.Select(e => new MethodEdgeRow(e.FrameId, e.Method, Round(e.Value, unit), Percent(e.Share)))];
        return new(details.Frame.FrameId, details.Frame.Method, details.Frame.Module, details.Frame.IsUserCode, unit, Round(details.Self, unit), Round(details.Inclusive, unit),
            Percent(details.Total > 0 ? details.Inclusive / details.Total : 0), Edges(details.Callers), Edges(details.Callees),
            [.. details.Threads.Select(t => new MethodThreadRow(t.ThreadId, t.Name, Round(t.Value, unit)))]);
    }

    [McpServerTool(Name = "trace_timeline", Title = "Timeline", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("What happened when: the trace cut into equal buckets, with each thread's dominant state per bucket as one character, the cores busy per bucket, the longest events (collections, lock waits, spans, UI freezes), event counts and counter ranges. Use it to find the stretch worth looking at, then pass its startMs and endMs to the other tools; call it again on that stretch for more detail.")]
    public async Task<TimelineResult> Timeline(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("Only this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part. Omit for the end of the trace.")] double? endMs = null,
        [Description("How many buckets to cut the window into, 4 to 120.")] int buckets = 40,
        [Description("At most this many threads, the most active first, 1 to 40.")] int maxThreads = 10,
        [Description("At most this many events, the longest first, 0 to 100.")] int maxEvents = 25,
        CancellationToken cancellationToken = default)
    {
        var timeline = await profiler.GetTimelineAsync(new(sessionId, startMs ?? 0, endMs ?? 0, Math.Clamp(buckets, 4, 120), Math.Clamp(maxThreads, 1, 40)), cancellationToken).ConfigureAwait(false);
        return new(Ms(timeline.StartMs), Ms(timeline.EndMs), Math.Round(timeline.BucketMs, 2), Legend, [.. timeline.Cpu.Select(c => Math.Round((double)c, 2))],
            [.. timeline.Lanes.Select(l => new TimelineThreadRow(l.ThreadId, l.Name, l.Kind, Ms(l.ActiveMs), string.Concat(l.States.Select(s => s < StateLetters.Length ? StateLetters[s] : ' '))))],
            timeline.HiddenThreads,
            timeline.Markers.GroupBy(m => m.Kind).ToDictionary(g => Name(g.Key), g => g.Count()),
            [.. timeline.Markers.Where(m => m.DurationMs > 0).OrderByDescending(m => m.DurationMs).Take(Math.Clamp(maxEvents, 0, 100)).OrderBy(m => m.TimeMs)
                .Select(m => new TimelineEventRow(m.EventId, m.Kind, Ms(m.TimeMs), Ms(m.DurationMs), m.ThreadId, m.Title))],
            [.. timeline.Counters.Where(c => c.Points.Count > 0).Select(c => new CounterSummaryRow(c.Name, c.Unit, Math.Round(c.Points.Min(p => p.Value), 2), Math.Round(c.Points.Average(p => p.Value), 2), Math.Round(c.Points.Max(p => p.Value), 2)))]);
    }

    [McpServerTool(Name = "trace_events", Title = "Events", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the events of one kind with their exact time and duration: garbage_collection (pauses), exception (type and message), contention (waits for a lock, named by where it was taken), jit, allocation (sampled, with bytes), span (Activity start and duration, nested by parentEventId), custom (events of the extra providers), thread_pool (starvation), ui_freeze (a UI thread away from its message loop). Paged; order by duration to see the worst first. trace_event gives one event's stack and properties.")]
    public async Task<EventPage> Events(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("The kind of event. Omit to list every kind together.")] TraceEventKind? kind = null,
        [Description("Only this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part. Omit for the end of the trace.")] double? endMs = null,
        [Description("Only these threads, by the threadId of the overview. Omit for all.")] int[]? threadIds = null,
        [Description("Only events whose title or detail contains this text, ignoring case.")] string? search = null,
        [Description("time (oldest first), duration (longest first) or value (largest allocation first).")] EventOrder orderBy = EventOrder.Time,
        [Description("Skip this many events: the nextOffset of the previous page.")] int offset = 0,
        [Description("At most this many events, 1 to 200.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 200);
        offset = Math.Max(0, offset);
        var page = await profiler.GetEventsAsync(new(sessionId, kind, startMs ?? 0, endMs ?? 0, threadIds, search, Name(orderBy), offset, limit), cancellationToken).ConfigureAwait(false);
        return new(page.Total, Ms(page.TotalDurationMs), [.. page.Items.Select(Event)], offset + page.Items.Count < page.Total ? offset + page.Items.Count : null);
    }

    [McpServerTool(Name = "trace_event_groups", Title = "Events grouped by title", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Events with the same title counted and timed together: every span of one name, every exception of one type, every wait for the lock taken at one place. Each group has its count, total, average, 95th percentile and maximum duration, and the id of its longest event. Use it to answer 'which operation is slow' or 'what is thrown most' in one call.")]
    public async Task<EventGroupResult> EventGroups(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("The kind of event. Omit to group every kind.")] TraceEventKind? kind = null,
        [Description("Only this part of the trace, in ms from its start.")] double? startMs = null,
        [Description("End of that part. Omit for the end of the trace.")] double? endMs = null,
        [Description("Only these threads, by the threadId of the overview. Omit for all.")] int[]? threadIds = null,
        [Description("Only events whose title or detail contains this text, ignoring case.")] string? search = null,
        [Description("total_duration, count, or value (bytes, for allocations).")] EventGroupOrder orderBy = EventGroupOrder.TotalDuration,
        [Description("At most this many groups, 1 to 100.")] int limit = 30,
        CancellationToken cancellationToken = default)
    {
        string sort = orderBy switch { EventGroupOrder.Count => "count", EventGroupOrder.Value => "value", _ => "total" };
        var groups = await profiler.GetEventGroupsAsync(new(sessionId, kind, startMs ?? 0, endMs ?? 0, threadIds, search, sort, 0, Math.Clamp(limit, 1, 100)), cancellationToken).ConfigureAwait(false);
        return new(groups.Total, [.. groups.Items.Select(g => new EventGroupRow(g.Title, g.Kind, g.Count, Ms(g.TotalMs), Ms(g.AverageMs), Ms(g.P95Ms), Ms(g.MaxMs), g.LongestEventId, g.Value > 0 ? g.Value : null))]);
    }

    [McpServerTool(Name = "trace_event", Title = "One event in detail", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("One event with everything recorded about it: its properties (an exception's message, a collection's generation and reason, a span's tags) and the call stack at the moment it happened, innermost frame first.")]
    public async Task<EventResult> EventDetails(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("From trace_events, trace_event_groups, trace_timeline or a finding.")] int eventId,
        [Description("At most this many stack frames, 1 to 200.")] int maxFrames = 40,
        CancellationToken cancellationToken = default)
    {
        var details = await profiler.GetEventAsync(new(sessionId, eventId), cancellationToken).ConfigureAwait(false);
        maxFrames = Math.Clamp(maxFrames, 1, 200);
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in details.Properties) properties[property.Name] = property.Value;
        return new(Event(details.Event), properties, [.. details.Stack.Take(maxFrames).Select(f => f.Method)], details.Stack.Count > maxFrames);
    }

    [McpServerTool(Name = "trace_compare", Title = "Compare two traces", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Compares two open traces method by method, matched by name: which methods cost more or less in sessionId than in baselineSessionId, ordered by how much their self value changed. Use it to check whether a change made things faster and what moved. Record both traces over the same scenario, or the difference is the scenario's.")]
    public async Task<CompareResult> Compare(
        [Description("The trace to compare against, usually recorded before the change.")] string baselineSessionId,
        [Description("The trace to judge, usually recorded after the change.")] string sessionId,
        [Description("What to add up: time in ms, allocations in bytes, contention in ms spent waiting for locks, or exceptions as a count.")] TraceMetric metric = TraceMetric.Time,
        [Description("For the time metric: which thread time counts. cpu, active (cpu plus native calls), blocked, or wall (all but idle).")] TraceTimeScope time = TraceTimeScope.Active,
        [Description("Fold framework frames into the application method that called them.")] bool userCodeOnly = true,
        [Description("At most this many methods, 1 to 100.")] int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var comparison = await profiler.CompareAsync(new(baselineSessionId, sessionId, Filter(metric, time, null, null, null, userCodeOnly), Math.Clamp(limit, 1, 100)), cancellationToken).ConfigureAwait(false);
        string unit = comparison.Unit;
        return new(unit, Round(comparison.BaselineTotal, unit), Round(comparison.Total, unit),
            comparison.BaselineTotal > 0 ? Math.Round((comparison.Total - comparison.BaselineTotal) / comparison.BaselineTotal * 100, 1) : 0, Ms(comparison.BaselineDurationMs), Ms(comparison.DurationMs),
            [.. comparison.Methods.Select(m => new MethodDeltaRow(m.Method, m.Module, Round(m.BaselineSelf, unit), Round(m.Self, unit), Round(m.Self - m.BaselineSelf, unit),
                Round(m.BaselineInclusive, unit), Round(m.Inclusive, unit), Round(m.Inclusive - m.BaselineInclusive, unit), m.FrameId))],
            "Totals depend on how long each recording ran. Compare methods, not totals, unless both traces cover the same work.");
    }

    [McpServerTool(Name = "trace_export", Title = "Export a trace", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Writes an open trace to a file in WpfStudio's trace folder and returns its path: speedscope (sampled stacks as JSON, for speedscope.app and other flame graph viewers) or recording (a copy of the recorded file, for PerfView or Visual Studio: a .nettrace file for modern .NET, an .etl file for .NET Framework).")]
    public async Task<ExportResult> Export(
        [Description("From trace_list, trace_stop or trace_open.")] string sessionId,
        [Description("speedscope or recording.")] TraceExportFormat format = TraceExportFormat.Speedscope,
        [Description("A file name without a folder. Defaults to the trace's own name.")] string? fileName = null,
        CancellationToken cancellationToken = default)
    {
        // A copy of the recording keeps the format it was recorded in, which its file name says.
        string source = (await profiler.GetSummaryAsync(sessionId, cancellationToken).ConfigureAwait(false)).Source;
        string extension = format == TraceExportFormat.Speedscope ? ".speedscope.json" : source.EndsWith(".etl", StringComparison.OrdinalIgnoreCase) ? ".etl" : ".nettrace";
        fileName ??= Path.GetFileNameWithoutExtension(source);
        // A name only: where the file goes is the IDE's decision, not the caller's.
        if (fileName.Length == 0 || fileName != Path.GetFileName(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || fileName is "." or "..")
            throw new McpException("fileName must be a plain file name, without a folder. The export is written to WpfStudio's trace folder.");
        if (!fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) fileName += extension;
        string directory = Path.Combine(options.TraceDirectory, "exports");
        string path = Path.Combine(directory, fileName);
        for (int copy = 2; File.Exists(path); copy++) path = Path.Combine(directory, fileName[..^extension.Length] + $" ({copy})" + extension);
        string written = await profiler.ExportAsync(new(sessionId, path, Name(format)), cancellationToken).ConfigureAwait(false);
        return new(written, Name(format), Math.Round(new FileInfo(written).Length / 1048576.0, 2), format == TraceExportFormat.Speedscope ? "https://www.speedscope.app (drop the file on the page; it is read in the browser, not uploaded)" : null);
    }

    private static TraceQueryFilter Filter(TraceMetric metric, TraceTimeScope time, double? startMs, double? endMs, int[]? threadIds, bool userCodeOnly)
    {
        if (startMs is < 0 || endMs is < 0 || (endMs is > 0 && startMs >= endMs)) throw new McpException("startMs and endMs are milliseconds from the start of the trace, with startMs before endMs.");
        var states = time switch
        {
            TraceTimeScope.Cpu => TraceStates.Cpu,
            TraceTimeScope.Blocked => TraceStates.Wall & ~TraceStates.Active,
            TraceTimeScope.Wall => TraceStates.Wall,
            _ => TraceStates.Active,
        };
        return new(startMs ?? 0, endMs ?? 0, threadIds is { Length: > 0 } ? threadIds : null, metric, states, userCodeOnly);
    }

    private static string Empty(double total, TraceMetric metric) => total > 0
        ? "Nothing reaches minPercent below this node."
        : metric switch
        {
            TraceMetric.Allocations => "No allocation samples match. The trace has them only when it was recorded with allocations on.",
            TraceMetric.Contention => "No lock contention matches: no thread waited for a lock here.",
            TraceMetric.Exceptions => "No exceptions match.",
            _ => "No samples match this filter. Widen the time range, the threads or the time scope (wall includes waiting).",
        };

    private static RecordingRow Recording(TraceRecordingStatus status) => new(status.RecordingId, status.ProcessId, status.ProcessName, Second(status.StartedAt), Math.Round(status.ElapsedSeconds, 1),
        Math.Round(status.BytesWritten / 1048576.0, 2), status.TargetExited, status.Path,
        status.Counters.Count > 0 ? [.. status.Counters.Select(c => new CounterRow(c.Name, c.Unit, Math.Round(c.Value, 2)))] : null, status.Error);

    private static TraceOverview Overview(TraceSummary s) => new(s.SessionId, s.ProcessName, s.ProcessId, s.Runtime, s.Source, Second(s.StartedAt), Ms(s.DurationMs), s.SampleCount, Math.Round(s.SampleIntervalMs, 2), s.IsComplete,
        [.. s.States.Where(t => t.Ms >= 0.05).Select(t => new StateTime(t.State, Ms(t.Ms)))],
        [.. s.Threads.OrderByDescending(t => t.RunningMs + t.NativeMs + t.BlockedMs).Take(12).Select(t => new ThreadRow(t.ThreadId, t.Name, t.Kind, Ms(t.RunningMs), Ms(t.NativeMs), Ms(t.BlockedMs), Ms(t.IdleMs)))],
        s.Threads.Count,
        new(s.Totals.GcCount, Ms(s.Totals.GcPauseMs), Ms(s.Totals.LongestGcPauseMs), s.Totals.Gen2Count, s.Totals.ExceptionCount, s.Totals.ContentionCount, Ms(s.Totals.ContentionMs), s.Totals.JitCount, Ms(s.Totals.JitMs),
            Math.Round(s.Totals.AllocatedBytes / 1048576.0, 1), s.Totals.SpanCount, s.Totals.CustomEventCount, s.Totals.UiFreezeCount, Ms(s.Totals.LongestUiFreezeMs)),
        [.. s.Modules.Take(8).Select(m => new ModuleRow(m.Module, Ms(m.SelfMs), m.IsUserCode))],
        [.. s.HotPath.Take(24).Select(h => new HotPathRow(h.NodeId, h.FrameId, h.Method, Ms(h.InclusiveMs), Ms(h.SelfMs), Percent(h.Share)))],
        [.. s.Findings.Select(f => new FindingRow(f.Id, f.Severity, f.Category, f.Title, f.Summary, f.Guidance,
            [.. f.Items.Take(5).Select(i => new EvidenceRow(i.Label, i.Detail, Math.Round(i.Value, 1), i.EndMs > 0 ? Ms(i.StartMs) : null, i.EndMs > 0 ? Ms(i.EndMs) : null, i.ThreadId, i.FrameId, i.EventId))]))],
        s.Limits, s.CounterNames);

    private static EventRow Event(TraceEventRow e) => new(e.EventId, e.Kind, Ms(e.TimeMs), Ms(e.DurationMs), e.ThreadId, e.Title, e.Detail.Length > 0 ? e.Detail : null, e.Value > 0 ? e.Value : null, e.ParentEventId >= 0 ? e.ParentEventId : null);

    /// <summary>A long call that says nothing looks hung, and some clients give up on a silent connection.</summary>
    private static async Task<T> WithProgress<T>(Task<T> work, IProgress<ProgressNotificationValue>? progress, string message, CancellationToken token)
    {
        if (progress is null) return await work.ConfigureAwait(false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(2), token)).ConfigureAwait(false) != work)
        {
            token.ThrowIfCancellationRequested();
            progress.Report(new() { Progress = (float)clock.Elapsed.TotalSeconds, Message = $"{message}: {clock.Elapsed.TotalSeconds:N0} s" });
        }
        return await work.ConfigureAwait(false);
    }

    private static string NameOnly(string method) => method.IndexOf('(') is > 0 and var open ? method[..open] : method;
    private static string Name<T>(T value) where T : struct, Enum => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
    private static double Ms(double value) => Math.Round(value, 1);
    private static DateTimeOffset Second(DateTimeOffset time) => new(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond, time.Offset);
    private static double Percent(double share) => Math.Round(share * 100, 1);
    private static double Round(double value, string unit) => unit == "ms" ? Math.Round(value, 1) : Math.Round(value);
}
