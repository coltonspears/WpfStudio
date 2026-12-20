using System.Collections.Concurrent;
using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Mcp.Tools;

public sealed record MemoryProcessRow(int ProcessId, string Name, string Runtime, double WorkingSetMb);

public sealed record MemoryProcessList(IReadOnlyList<MemoryProcessRow> Processes);

/// <param name="RetainedMb">What all instances of the type keep alive together: the memory that would be freed if they were all released.</param>
public sealed record MemoryTypeRow(string TypeKey, string Type, string Module, int Count, double ShallowMb, double RetainedMb);

/// <param name="RetainedMb">What this one object keeps alive.</param>
public sealed record MemoryObjectRow(int ObjectId, string Type, double ShallowKb, double RetainedMb, string Generation, bool Reachable);

public sealed record MemoryInsightRow(string Id, string Severity, string Category, string Title, string Summary, string Guidance, IReadOnlyList<MemoryEvidenceRow> Evidence);

public sealed record MemoryEvidenceRow(string Label, string Detail, int Count, double Mb, string? TypeKey = null, int? ObjectId = null);

/// <param name="Insights">Automatic inspections, most severe first: likely leaks, waste such as duplicate strings, runtime conditions.</param>
/// <param name="TopTypes">The types that keep the most memory alive.</param>
/// <param name="TopObjects">The single objects that keep the most memory alive.</param>
/// <param name="Notes">What the snapshot could not read.</param>
public sealed record MemorySnapshot(string SessionId, string Source, string Runtime, string Architecture, int Objects, double ManagedMb, double ReachableMb, double UnreachableMb,
    bool Complete, IReadOnlyList<MemoryInsightRow> Insights, IReadOnlyList<MemoryTypeRow> TopTypes, IReadOnlyList<MemoryObjectRow> TopObjects, IReadOnlyList<string> Notes, int TypeCount);

public sealed record MemoryTypeList(int TypeCount, IReadOnlyList<MemoryTypeRow> Types);

public sealed record MemoryObjectList(int Total, IReadOnlyList<MemoryObjectRow> Objects, int? NextOffset = null);

public sealed record MemoryFieldRow(string Name, string Type, string Value, int? ObjectId = null);

/// <param name="RootPaths">Why the object is alive: each path reads from a GC root down to the object, one reference per step.</param>
/// <param name="Evidence">What the profiler noticed about this object.</param>
public sealed record MemoryObjectResult(MemoryObjectRow Object, string Preview, IReadOnlyList<MemoryFieldRow> Fields, IReadOnlyList<IReadOnlyList<string>> RootPaths,
    IReadOnlyList<string> Evidence, int IncomingReferences, int OutgoingReferences, bool Truncated);

public enum MemoryTypeOrder { Retained, Shallow, Count }

/// <summary>The memory profiler's tools: snapshot a process's managed heap, then ask what is on it and what keeps it there.</summary>
public sealed class MemoryToolProvider(IMemoryProfiler profiler) : IMcpToolProvider, IAsyncDisposable
{
    /// <summary>Each snapshot holds a whole heap in a worker process of its own.</summary>
    internal const int MaxSnapshots = 3;
    private readonly ConcurrentDictionary<string, IMemorySession> _sessions = new(StringComparer.Ordinal);

    public string Id => "memory";
    public string Title => "Memory profiler";
    public string Summary => "Snapshot a .NET process's managed heap and read it: what is large, what is leaking, and what keeps an object alive.";

    public string Instructions =>
        """
        Use these to find out what fills a .NET process's memory and why it is not collected.
        1. memory_capture a process (or open a dump file). Read its insights first: they name likely leaks and waste.
        2. memory_types ranks types by what they keep alive (retained), which is what matters for a leak, not by their own size.
        3. memory_objects lists the instances of a type; memory_object shows one instance's fields and its root paths, which say exactly which reference chain keeps it alive.
        A snapshot is a moment in time. To see growth, capture, exercise the scenario, capture again and compare the two type lists yourself. Close snapshots when done: each holds a whole heap.
        Both .NET (Core) and .NET Framework processes can be captured.
        """;

    private MemoryTools? _tools;

    // One tools object for the provider's life: it counts the captures in progress, which a restarted server must still see.
    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(_tools ??= new MemoryTools(profiler, _sessions));

    public async ValueTask DisposeAsync()
    {
        foreach (string id in _sessions.Keys)
            if (_sessions.TryRemove(id, out var session)) await session.DisposeAsync().ConfigureAwait(false);
    }
}

internal sealed class MemoryTools(IMemoryProfiler profiler, ConcurrentDictionary<string, IMemorySession> sessions)
{
    private const double Mb = 1048576.0;
    private readonly object _slots = new();
    /// <summary>Captures that have taken a place and are still reading their heap.</summary>
    private int _capturing;

    [McpServerTool(Name = "memory_list_processes", Title = "List .NET processes", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the running .NET and .NET Framework processes whose managed heap memory_capture can snapshot.")]
    public async Task<MemoryProcessList> ListProcesses(CancellationToken cancellationToken) =>
        new([.. (await profiler.GetProcessesAsync(cancellationToken).ConfigureAwait(false)).Select(p => new MemoryProcessRow(p.Id, p.Name, p.RuntimeHint, Math.Round(p.WorkingSetBytes / Mb, 1)))]);

    [McpServerTool(Name = "memory_capture", Title = "Snapshot a managed heap", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Takes a snapshot of a process's managed heap, or opens a dump file, and analyzes it: every object, what refers to what, and how much each object keeps alive. Returns a sessionId and an overview with insights. A live process is paused only while its memory is cloned, usually well under a second, and keeps running. Analysis of a large heap can take a minute. At most three snapshots are open at a time.")]
    public async Task<MemorySnapshot> Capture(
        [Description("The process to snapshot, from memory_list_processes. Omit when giving dumpPath.")] int? processId = null,
        [Description("Full path of a memory dump (.dmp) to open instead of a live process.")] string? dumpPath = null,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (processId is null == string.IsNullOrWhiteSpace(dumpPath)) throw new McpException("Give exactly one of processId (from memory_list_processes) or dumpPath.");
        // A capture takes its place before it reads the heap. Checked only against the snapshots that are open, several
        // captures at once would each find room and each keep a whole heap.
        lock (_slots)
        {
            if (sessions.Count + _capturing >= MemoryToolProvider.MaxSnapshots)
                throw new McpException(sessions.IsEmpty
                    ? $"{MemoryToolProvider.MaxSnapshots} snapshots are being captured already. Wait for one to finish, then close one with memory_close before capturing another."
                    : $"{MemoryToolProvider.MaxSnapshots} snapshots are open already{(_capturing > 0 ? ", counting the ones being captured" : "")}: {string.Join(", ", sessions.Keys)}. Close one with memory_close first.");
            _capturing++;
        }
        try
        {
            return await CaptureAsync(processId, dumpPath, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_slots) _capturing--;
        }
    }

    private async Task<MemorySnapshot> CaptureAsync(int? processId, string? dumpPath, IProgress<ProgressNotificationValue>? progress, CancellationToken cancellationToken)
    {
        HeapCaptureRequest request;
        if (processId is int id)
        {
            var process = (await profiler.GetProcessesAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Id == id)
                ?? throw new McpException($"Process {id} is not a running .NET process. See memory_list_processes.");
            request = new(ProcessId: id, ProcessStartTimeUtcTicks: process.StartTimeUtcTicks);
        }
        else
        {
            string path = Path.GetFullPath(dumpPath!);
            if (!File.Exists(path)) throw new McpException($"There is no file at {path}.");
            request = new(DumpPath: path);
        }
        progress?.Report(new() { Progress = 0, Message = "Capturing and analyzing the heap" });
        var session = await profiler.OpenAsync(request, cancellationToken).ConfigureAwait(false);
        string sessionId = Guid.NewGuid().ToString("N")[..12];
        sessions[sessionId] = session;
        var s = session.Summary;
        return new(sessionId, s.Source, s.Runtime, s.Architecture, s.ObjectCount, Megabytes(s.ManagedBytes), Megabytes(s.ReachableBytes), Megabytes(s.UnreachableBytes), s.IsComplete,
            [.. (s.Insights ?? []).Select(i => new MemoryInsightRow(i.Id, i.Severity, i.Category, i.Title, i.Summary, i.Guidance,
                [.. i.Items.Take(5).Select(e => new MemoryEvidenceRow(e.Label, e.Detail, e.Count, Megabytes(e.Bytes), e.TypeKey, e.ObjectId))]))],
            [.. s.Types.OrderByDescending(t => t.RetainedBytes).Take(15).Select(Type)],
            [.. (s.TopRetainers ?? []).Take(10).Select(Object)], s.CoverageNotes, s.Types.Count);
    }

    [McpServerTool(Name = "memory_types", Title = "Types on the heap", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("The types on a snapshot's heap, ranked by retained size (what their instances keep alive together, the default), by their own shallow size, or by instance count. search narrows by type or module name. Use it to find the type that is leaking, then memory_objects with its typeKey.")]
    public Task<MemoryTypeList> Types(
        [Description("From memory_capture.")] string sessionId,
        [Description("Only types whose name or module contains this text, ignoring case.")] string? search = null,
        [Description("retained, shallow or count.")] MemoryTypeOrder orderBy = MemoryTypeOrder.Retained,
        [Description("At most this many types, 1 to 200.")] int limit = 30)
    {
        var types = Session(sessionId).Summary.Types.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(search)) types = types.Where(t => t.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || t.Module.Contains(search, StringComparison.OrdinalIgnoreCase));
        var matching = types.ToArray();
        var ordered = orderBy switch
        {
            MemoryTypeOrder.Shallow => matching.OrderByDescending(t => t.Bytes),
            MemoryTypeOrder.Count => matching.OrderByDescending(t => t.Count),
            _ => matching.OrderByDescending(t => t.RetainedBytes),
        };
        return Task.FromResult(new MemoryTypeList(matching.Length, [.. ordered.Take(Math.Clamp(limit, 1, 200)).Select(Type)]));
    }

    [McpServerTool(Name = "memory_objects", Title = "Instances of a type", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the instances of one type, the ones that keep the most memory alive first. Paged. Pass an objectId to memory_object to see what that instance holds and what holds it.")]
    public async Task<MemoryObjectList> Objects(
        [Description("From memory_capture.")] string sessionId,
        [Description("The typeKey of a type row, from memory_capture or memory_types.")] string typeKey,
        [Description("Skip this many instances: the nextOffset of the previous page.")] int offset = 0,
        [Description("At most this many instances, 1 to 100.")] int limit = 25,
        CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(0, offset);
        var page = await Session(sessionId).GetObjectsAsync(new(typeKey, Skip: offset, Take: limit), cancellationToken).ConfigureAwait(false);
        return new(page.TotalCount, [.. page.Objects.Select(Object)], offset + page.Objects.Count < page.TotalCount ? offset + page.Objects.Count : null);
    }

    [McpServerTool(Name = "memory_object", Title = "One object in detail", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("One object: its field values, and its root paths: the chains of references, from a GC root (a static field, a thread's stack, a handle) down to the object, that keep it alive. To free the object, one reference on every path has to go. Fields that hold objects carry an objectId to follow.")]
    public async Task<MemoryObjectResult> ObjectDetails(
        [Description("From memory_capture.")] string sessionId,
        [Description("From memory_objects, a top object, a field or an insight.")] int objectId,
        [Description("At most this many fields, 1 to 200.")] int maxFields = 40,
        CancellationToken cancellationToken = default)
    {
        var details = await Session(sessionId).InspectAsync(objectId, cancellationToken).ConfigureAwait(false);
        maxFields = Math.Clamp(maxFields, 1, 200);
        return new(Object(details.Object), details.Preview,
            [.. details.Fields.Take(maxFields).Select(f => new MemoryFieldRow(f.Name, f.Type, f.Value.Length > 200 ? f.Value[..200] + "…" : f.Value, f.ObjectId))],
            [.. details.RootPaths.Take(4).Select(p => (IReadOnlyList<string>)[.. p.References.Select(Step)])],
            details.Evidence, details.IncomingCount, details.OutgoingCount, details.FieldsTruncated || details.PathsTruncated || details.Fields.Count > maxFields || details.RootPaths.Count > 4);
    }

    [McpServerTool(Name = "memory_close", Title = "Close a snapshot", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Closes a snapshot taken with memory_capture and frees the memory it holds. The process it was taken from is not affected.")]
    public async Task<Done> Close([Description("From memory_capture.")] string sessionId)
    {
        if (sessions.TryRemove(sessionId, out var session)) await session.DisposeAsync().ConfigureAwait(false);
        return new("The snapshot is closed.");
    }

    private IMemorySession Session(string id) => sessions.TryGetValue(id, out var session) ? session
        : throw new McpException($"There is no open snapshot '{id}'. Snapshots do not survive a restart of the IDE; take one with memory_capture.{(sessions.IsEmpty ? "" : " Open: " + string.Join(", ", sessions.Keys) + ".")}");

    private static string Step(MemoryReferenceInfo reference) => reference.IsRoot
        ? $"[{reference.Kind} root] {reference.Owner}{(reference.Label.Length > 0 ? "." + reference.Label : "")} -> {reference.Target}"
        : $"{reference.Owner}.{reference.Label} -> {reference.Target}";

    private static MemoryTypeRow Type(MemoryTypeSummary type) => new(type.Key, type.Name, type.Module, type.Count, Megabytes(type.Bytes), Megabytes(type.RetainedBytes));

    private static MemoryObjectRow Object(MemoryObjectInfo info) => new(info.Id, info.Type, Math.Round(info.ShallowBytes / 1024.0, 2), Megabytes(info.RetainedBytes), info.Generation, info.IsReachable);

    private static double Megabytes(long bytes) => Math.Round(bytes / Mb, 3);
}
