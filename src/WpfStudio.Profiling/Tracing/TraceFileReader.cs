using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Analysis;
using Microsoft.Diagnostics.Tracing.Etlx;
using TraceLog = Microsoft.Diagnostics.Tracing.Etlx.TraceLog;
using Microsoft.Diagnostics.Tracing.EventPipe;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.Profiling.Tracing;

/// <summary>
/// Reads a recording into a <see cref="TraceModel"/>: a <c>.nettrace</c> file (EventPipe, as this profiler or
/// dotnet-trace writes them for modern .NET) or an <c>.etl</c> file (Windows event tracing, as this profiler writes
/// them for .NET Framework, and PerfView for anything).
/// </summary>
internal static partial class TraceFileReader
{
    private const int MaxCustomEvents = 200_000;
    private const string RuntimeProvider = "Microsoft-Windows-DotNETRuntime";
    private const string ActivityProvider = "Microsoft-Diagnostics-DiagnosticSource";

    private static readonly HashSet<string> IgnoredProviders = new(StringComparer.Ordinal)
    {
        "Microsoft-Windows-DotNETRuntimeRundown", "Microsoft-DotNETCore-SampleProfiler", "Microsoft-DotNETCore-EventPipe",
        "Microsoft-Windows-DotNETRuntimePrivate", "System.Threading.Tasks.TplEventSource",
        // What Windows itself writes into an .etl file, and what merging one adds.
        "Windows Kernel", "MSNT_SystemTrace", "KernelTraceControl",
    };

    public static bool IsEventTrace(string path) => path.EndsWith(".etl", StringComparison.OrdinalIgnoreCase);

    /// <param name="processId">The process an <c>.etl</c> file was recorded for, when the caller knows: such a file holds every process of the machine.</param>
    public static TraceModel Read(string path, CancellationToken token, int? processId = null)
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("The trace file does not exist.", full);
        bool windows = IsEventTrace(full);
        if (windows && !OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("An .etl file is a Windows event trace, and only Windows can read one.");
        // TraceEvent indexes the recording into a file of its own before it can resolve stacks. It is scratch data.
        string index = Path.Combine(Path.GetTempPath(), "wpfstudio-trace-" + Guid.NewGuid().ToString("N") + ".etlx");
        try
        {
            try
            {
                // Symbol files are not read: native frames stay modules, and a server is never asked for anything.
                if (windows) TraceLog.CreateFromEventTraceLogFile(full, index, new TraceLogOptions { ContinueOnError = true, ShouldResolveSymbols = static _ => false, ConversionLog = TextWriter.Null });
                else TraceLog.CreateFromEventPipeDataFile(full, index, new TraceLogOptions { ContinueOnError = true });
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not IOException and not UnauthorizedAccessException)
            {
                throw new InvalidDataException($"The file is not a readable {(windows ? ".etl" : ".nettrace")} recording: " + ex.Message, ex);
            }
            token.ThrowIfCancellationRequested();
            using var log = new TraceLog(index);
            return Read(log, full, windows, processId, token);
        }
        finally
        {
            try
            {
                File.Delete(index);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static TraceModel Read(TraceLog log, string path, bool windows, int? processId, CancellationToken token)
    {
        var builder = new TraceModelBuilder
        {
            Source = path, DurationMs = log.SessionDuration.TotalMilliseconds, EventCount = log.EventCount, LostEvents = log.EventsLost,
            ProcessorCount = log.NumberOfProcessors, StartedAt = new DateTimeOffset(log.SessionStartTime.ToUniversalTime(), TimeSpan.Zero),
        };
        var process = windows ? EtwProcess(log, processId) : log.Processes.OrderByDescending(p => p.Threads.Count()).FirstOrDefault();
        builder.ProcessId = process?.ProcessID ?? 0;
        builder.CommandLine = process?.CommandLine ?? "";
        builder.ProcessName = ProcessName(process?.Name ?? "", builder.CommandLine);
        var stacks = new StackMapper(log, builder, native: windows);
        var scheduler = windows ? new EtwEvents(builder, stacks, builder.ProcessId, log.SampleProfileInterval.TotalMilliseconds) : null;
        var contention = new Dictionary<int, (double Time, int Stack, string Owner)>();
        var spanStarts = new Dictionary<string, (double Time, int Thread, int Stack, string Title, string Source)>(StringComparer.Ordinal);
        var customStarts = new Dictionary<(string Provider, string Task, Guid Activity, int Thread), (double Time, int Stack, string Detail)>();
        // The spelling the runtime gives each module's file. The trace library keeps a path in lower case when Windows named the file first.
        var modulePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int custom = 0, seen = 0;
        double recordedMs = 0, suspendedAt = -1;
        foreach (TraceEvent data in log.Events)
        {
            if ((++seen & 0xFFF) == 0) token.ThrowIfCancellationRequested();
            double time = data.TimeStampRelativeMSec;
            if (data is ModuleLoadUnloadTraceData loaded && loaded.ModuleILPath is { Length: > 0 } file) modulePaths[file] = file;
            // In a Windows recording the runtime describes its methods after sampling stopped: that is not part of what was recorded.
            if (scheduler is not null && data.ProviderGuid != ClrRundownTraceEventParser.ProviderGuid) recordedMs = time;
            if (scheduler is not null)
            {
                if (!scheduler.Accept(data, time)) continue;
            }
            else if (data is ClrThreadSampleTraceData sample)
            {
                if (sample.Type is ClrThreadSampleType.Managed or ClrThreadSampleType.External)
                    builder.AddSample(time, data.ThreadID, stacks.Node(data.CallStackIndex()), sample.Type == ClrThreadSampleType.Managed);
                continue;
            }
            string provider = data.ProviderName;
            if (IgnoredProviders.Contains(provider)) continue;
            string name = data.EventName;
            if (name == "EventCounters")
            {
                ReadCounter(builder, data, provider, time);
                continue;
            }
            if (provider == RuntimeProvider)
            {
                switch (name)
                {
                    case "Exception/Start":
                        builder.AddEvent(new(TraceEventKind.Exception, time, 0, data.ThreadID, stacks.Node(data.CallStackIndex()), Text(data, "ExceptionType"), Text(data, "ExceptionMessage")));
                        break;
                    case "Contention/Start":
                        contention[data.ThreadID] = (time, stacks.Node(data.CallStackIndex()), Text(data, "LockOwnerThreadID"));
                        scheduler?.Contending(data.ThreadID, true);
                        break;
                    case "Contention/Stop":
                        scheduler?.Contending(data.ThreadID, false);
                        if (contention.Remove(data.ThreadID, out var wait))
                        {
                            double duration = data.PayloadByName("DurationNs") is double ns && ns > 0 ? ns / 1_000_000 : time - wait.Time;
                            string detail = wait.Owner is "" or "0" ? "" : "Held by thread " + wait.Owner + ".";
                            builder.AddEvent(new(TraceEventKind.Contention, wait.Time, duration, data.ThreadID, wait.Stack, "Lock taken in " + stacks.CallSite(wait.Stack), detail));
                        }
                        break;
                    // The runtime suspends the program's threads, to collect garbage mostly: what stops a thread then is not a lock.
                    case "GC/SuspendEEStart":
                        suspendedAt = time;
                        break;
                    case "GC/RestartEEStop":
                        if (suspendedAt >= 0) scheduler?.Paused(suspendedAt, time);
                        suspendedAt = -1;
                        break;
                    case "GC/AllocationTick":
                        builder.AddEvent(new(TraceEventKind.Allocation, time, 0, data.ThreadID, stacks.Node(data.CallStackIndex()), TypeName(Text(data, "TypeName")), Text(data, "AllocationKind") + " object heap")
                        { Value = Number(data, "AllocationAmount64") is > 0 and var bytes ? bytes : Number(data, "AllocationAmount") });
                        break;
                    case "ThreadPoolWorkerThreadAdjustment/Adjustment" when Text(data, "Reason") == "Starvation":
                        builder.AddEvent(new(TraceEventKind.ThreadPool, time, 0, data.ThreadID, 0, "Thread pool starvation", $"The pool added a worker because queued work was not being picked up ({Text(data, "NewWorkerThreadCount")} workers)."));
                        break;
                }
                continue;
            }
            if (provider == ActivityProvider)
            {
                // An event that describes itself, as the desktop runtime writes them for Windows, keeps its method's name.
                if (name is "Activity/Start" or "ActivityStart" or "ActivityStart/Start") ReadSpan(builder, stacks, data, false, spanStarts);
                else if (name is "Activity/Stop" or "ActivityStop" or "ActivityStop/Stop") ReadSpan(builder, stacks, data, true, spanStarts);
                continue;
            }
            if (provider == "System.Runtime" || ++custom > MaxCustomEvents) continue;
            ReadCustom(builder, stacks, data, customStarts);
        }
        if (recordedMs > 0) builder.DurationMs = recordedMs;
        builder.SpellModules(modulePaths);
        // What was still running when recording stopped.
        foreach (var (key, start) in spanStarts)
            builder.AddEvent(new(TraceEventKind.Span, start.Time, Math.Max(0, builder.DurationMs - start.Time), start.Thread, start.Stack, start.Title + " (unfinished)", start.Source) { Key = key });
        scheduler?.Complete();
        // Names a thread was given (by the application, or by the runtime for its own threads) help where frames say nothing.
        if (windows && process is not null)
            foreach (var thread in process.Threads) builder.NameThread(thread.ThreadID, thread.ThreadInfo ?? "");
        ReadRuntime(log, builder, windows ? builder.ProcessId : null, token);
        builder.Runtime = windows && process is not null && EtwRuntimeName(process, builder.Runtime) is { } desktop ? desktop : RuntimeName(stacks.RuntimeDirectory, builder.Runtime);
        // Without the runtime's closing description of its methods, code compiled before recording started has no name.
        builder.IsComplete = stacks.UnresolvedShare < 0.2;
        return builder.Build();
    }

    private static void ReadRuntime(TraceLog log, TraceModelBuilder builder, int? processId, CancellationToken token)
    {
        var source = log.Events.GetSource();
        source.NeedLoadedDotNetRuntimes();
        source.Process();
        token.ThrowIfCancellationRequested();
        foreach (var process in source.Processes())
        {
            var runtime = process.LoadedDotNetRuntime();
            if (runtime is null || (processId is int only && process.ProcessID != only)) continue;
            if (builder.Runtime.Length == 0) builder.Runtime = runtime.RuntimeVersion ?? "";
            foreach (var gc in runtime.GC.GCs)
            {
                if (!double.IsFinite(gc.PauseStartRelativeMSec) || !double.IsFinite(gc.PauseDurationMSec)) continue;
                bool background = gc.Type == GCType.BackgroundGC;
                string heap = double.IsFinite(gc.HeapSizeBeforeMB) && double.IsFinite(gc.HeapSizeAfterMB) ? $"; heap {gc.HeapSizeBeforeMB:N1} MB to {gc.HeapSizeAfterMB:N1} MB" : "";
                builder.AddEvent(new(TraceEventKind.GarbageCollection, gc.PauseStartRelativeMSec, Math.Max(0, gc.PauseDurationMSec), 0, 0,
                    $"Gen {gc.Generation} {(background ? "background" : "blocking")} collection", $"{gc.Reason}{heap}")
                {
                    Value = gc.Generation,
                    Properties =
                    [
                        new("Number", gc.Number.ToString(CultureInfo.InvariantCulture)), new("Generation", gc.Generation.ToString(CultureInfo.InvariantCulture)),
                        new("Reason", gc.Reason.ToString()), new("Type", gc.Type.ToString()), new("Pause ms", Round(gc.PauseDurationMSec)),
                        new("Duration ms", Round(gc.DurationMSec)), new("Heap before MB", Round(gc.HeapSizeBeforeMB)), new("Heap after MB", Round(gc.HeapSizeAfterMB)),
                        new("Promoted MB", Round(gc.PromotedMB)), new("Allocated since last MB", Round(gc.AllocedSinceLastGCMB)),
                    ],
                });
            }
            foreach (var method in runtime.JIT.Methods)
            {
                if (!double.IsFinite(method.StartTimeMSec) || !double.IsFinite(method.CompileCpuTimeMSec)) continue;
                builder.AddEvent(new(TraceEventKind.Jit, method.StartTimeMSec, Math.Max(0, method.CompileCpuTimeMSec), method.ThreadID, 0,
                    FrameNames.Display(method.MethodName ?? "?"), $"{method.OptimizationTier}; {method.ILSize:N0} bytes of IL to {method.NativeSize:N0} bytes of code")
                { Value = method.NativeSize });
            }
        }
    }

    private static void ReadCounter(TraceModelBuilder builder, TraceEvent data, string provider, double time)
    {
        if (data.PayloadValue(0) is not IDictionary<string, object> outer || !outer.TryGetValue("Payload", out var inner) || inner is not IDictionary<string, object> payload) return;
        string name = payload.TryGetValue("Name", out var n) ? n?.ToString() ?? "" : "";
        if (name.Length == 0) return;
        bool sum = payload.TryGetValue("CounterType", out var type) && type?.ToString() == "Sum";
        if (!payload.TryGetValue(sum ? "Increment" : "Mean", out var raw) || raw is null) return;
        double value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        if (!double.IsFinite(value)) return;
        string display = payload.TryGetValue("DisplayName", out var d) && d?.ToString() is { Length: > 0 } text ? text : name;
        string unit = payload.TryGetValue("DisplayUnits", out var u) ? u?.ToString() ?? "" : "";
        builder.AddCounter(provider == "System.Runtime" ? name : provider + "/" + name, display, sum ? (unit.Length == 0 ? "per interval" : unit + " per interval") : unit, time, value);
    }

    private static void ReadSpan(TraceModelBuilder builder, StackMapper stacks, TraceEvent data, bool stop,
        Dictionary<string, (double Time, int Thread, int Stack, string Title, string Source)> starts)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (data.PayloadByName("Arguments") is IEnumerable arguments)
            foreach (object? item in arguments)
                if (item is IDictionary<string, object> pair && pair.TryGetValue("Key", out var key) && key is not null)
                    values[key.ToString()!] = pair.TryGetValue("Value", out var value) ? value?.ToString() ?? "" : "";
        string source = Text(data, "SourceName");
        string title = values.GetValueOrDefault("DisplayName") is { Length: > 0 } display ? display : Text(data, "ActivityName");
        string? known = SpanKey(values.GetValueOrDefault("TraceId"), values.GetValueOrDefault("SpanId"), values.GetValueOrDefault("Id"));
        string id = known ?? $"{data.ThreadID}/{title}";
        double time = data.TimeStampRelativeMSec;
        if (!stop)
        {
            starts[id] = (time, data.ThreadID, stacks.Node(data.CallStackIndex()), title, source);
            return;
        }
        double duration = long.TryParse(values.GetValueOrDefault("DurationTicks"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ? ticks / 10_000.0 : 0;
        bool started = starts.Remove(id, out var start);
        var properties = new List<TraceProperty> { new("Source", source) };
        string tags = Tags(values.GetValueOrDefault("Tags") ?? "", properties);
        foreach (string key in (string[])["Kind", "Status", "StatusDescription", "TraceId", "SpanId", "ParentSpanId"])
            if (values.GetValueOrDefault(key) is { Length: > 0 } value && value != "Unset" && value.AsSpan().ContainsAnyExcept('0')) properties.Add(new(key, value));
        // A span without W3C ids is known by its text id, and names its parent by the parent's.
        if (known is not null && known == values.GetValueOrDefault("Id"))
            foreach (string key in (string[])["Id", "ParentId"])
                if (values.GetValueOrDefault(key) is { Length: > 0 } value) properties.Add(new(key, value));
        builder.AddEvent(new(TraceEventKind.Span, started ? start.Time : Math.Max(0, time - duration), started && duration <= 0 ? time - start.Time : duration,
            started ? start.Thread : data.ThreadID, started ? start.Stack : stacks.Node(data.CallStackIndex()), title, tags.Length == 0 ? source : source + " · " + tags)
        {
            Key = id, Properties = properties,
            ParentKey = SpanKey(values.GetValueOrDefault("TraceId"), values.GetValueOrDefault("ParentSpanId"), values.GetValueOrDefault("ParentId")),
        });
    }

    /// <summary>
    /// What a span is known by, and by which it names its parent. An activity has ids of one of two kinds: a trace id
    /// and a span id (W3C), or one text that grows with each level, which is what .NET Framework gives an activity
    /// unless the program says otherwise. One program can hold both: on .NET Framework a span that an activity
    /// source starts under a span with a text id gets W3C ids of its own, a new trace id among them, and no parent
    /// span id. So a span goes by its span id when it has one and by its text id when not, and so does its parent.
    /// </summary>
    internal static string? SpanKey(string? traceId, string? spanId, string? id)
    {
        if (spanId is { Length: > 0 } && spanId.AsSpan().ContainsAnyExcept('0')) return traceId + "/" + spanId;
        return id is { Length: > 0 } ? id : null;
    }

    private static void ReadCustom(TraceModelBuilder builder, StackMapper stacks, TraceEvent data,
        Dictionary<(string Provider, string Task, Guid Activity, int Thread), (double Time, int Stack, string Detail)> starts)
    {
        string name = data.EventName;
        double time = data.TimeStampRelativeMSec;
        var properties = new List<TraceProperty>();
        string[] names = data.PayloadNames;
        for (int i = 0; i < names.Length && i < 16; i++)
        {
            string value;
            try
            {
                value = data.PayloadString(i) ?? "";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                value = "?";
            }
            properties.Add(new(names[i], value.Length > 300 ? value[..300] + "…" : value));
        }
        string detail = string.Join(", ", properties.Select(p => p.Name + "=" + p.Value));
        bool start = data.Opcode == TraceEventOpcode.Start, stop = data.Opcode == TraceEventOpcode.Stop;
        string task = start || stop ? name[..Math.Max(0, name.LastIndexOf('/'))] : name;
        if (task.Length == 0) task = name;
        // An activity id pairs a start with its stop across threads; without one the thread does.
        var key = (data.ProviderName, task, data.ActivityID, data.ActivityID == Guid.Empty ? data.ThreadID : 0);
        if (start)
        {
            starts[key] = (time, stacks.Node(data.CallStackIndex()), detail);
            return;
        }
        if (stop && starts.Remove(key, out var begun))
        {
            builder.AddEvent(new(TraceEventKind.Custom, begun.Time, time - begun.Time, data.ThreadID, begun.Stack, data.ProviderName + "/" + task,
                detail.Length == 0 ? begun.Detail : begun.Detail.Length == 0 ? detail : begun.Detail + "; " + detail) { Properties = properties });
            return;
        }
        builder.AddEvent(new(TraceEventKind.Custom, time, 0, data.ThreadID, stacks.Node(data.CallStackIndex()), data.ProviderName + "/" + name, detail) { Properties = properties });
    }

    /// <summary>Activity tags arrive as <c>[key, value],[key, value]</c>.</summary>
    private static string Tags(string text, List<TraceProperty> properties)
    {
        var parts = new List<string>();
        foreach (Match match in TagPattern().Matches(text))
        {
            properties.Add(new(match.Groups[1].Value, match.Groups[2].Value));
            parts.Add(match.Groups[1].Value + "=" + match.Groups[2].Value);
        }
        return string.Join(", ", parts);
    }

    private static string Text(TraceEvent data, string name)
    {
        try
        {
            return data.PayloadByName(name)?.ToString() ?? "";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "";
        }
    }

    private static double Number(TraceEvent data, string name)
    {
        try
        {
            return data.PayloadByName(name) is IConvertible value ? value.ToDouble(CultureInfo.InvariantCulture) : 0;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            return 0;
        }
    }

    private static string Round(double value) => double.IsFinite(value) ? value.ToString("0.###", CultureInfo.InvariantCulture) : "";

    private static string TypeName(string name) => name.Length == 0 ? "(unknown type)" : FrameNames.Display(name + ".x()") is var display && display.EndsWith(".x()", StringComparison.Ordinal) ? display[..^4] : name;

    /// <summary>A process started through the <c>dotnet</c> host is named after the assembly it runs.</summary>
    private static string ProcessName(string name, string commandLine)
    {
        if (!name.Equals("dotnet", StringComparison.OrdinalIgnoreCase) && name.Length > 0) return name;
        foreach (string part in commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            string trimmed = part.Trim('"');
            if (trimmed.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFileNameWithoutExtension(trimmed.Replace('\\', '/'));
        }
        return name.Length == 0 ? "process" : name;
    }

    private static string RuntimeName(string? runtimeDirectory, string version)
    {
        // The shared framework directory carries the version people know (10.0.2); the runtime reports its file version.
        if (runtimeDirectory is not null && RuntimeDirectoryPattern().Match(runtimeDirectory.Replace('\\', '/')) is { Success: true } match) return ".NET " + match.Groups[1].Value;
        return version.Length == 0 ? ".NET" : ".NET runtime " + version.TrimStart('V', 'v', ' ');
    }

    [GeneratedRegex(@"\[([^,\]]+), ([^\]]*)\]")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"/Microsoft\.NETCore\.App/(\d+\.\d+\.\d+[^/]*)/", RegexOptions.IgnoreCase)]
    private static partial Regex RuntimeDirectoryPattern();

    /// <summary>
    /// Maps TraceEvent's stacks, which distinguish every instruction, onto method-level stacks. A Windows recording
    /// has native frames too, which <see cref="TraceModelBuilder.Push"/> folds by module.
    /// </summary>
    private sealed class StackMapper(TraceLog log, TraceModelBuilder builder, bool native = false)
    {
        private readonly int[] _nodes = NewFilled(log.CallStacks.Count);
        private readonly int[] _methodFrames = NewFilled(log.CodeAddresses.Methods.Count);
        private readonly Dictionary<string, int> _unresolved = new(StringComparer.Ordinal);
        private readonly Stack<CallStackIndex> _pending = new();
        private readonly HashSet<int> _unresolvedFrames = [];
        private long _resolvedLeaves, _unresolvedLeaves;
        public string? RuntimeDirectory { get; private set; }
        public double UnresolvedShare => _resolvedLeaves + _unresolvedLeaves == 0 ? 0 : (double)_unresolvedLeaves / (_resolvedLeaves + _unresolvedLeaves);

        /// <summary>True when the stack has a managed frame. Without native frames every stack counts as managed.</summary>
        public bool HasManaged(int node) => !native ? node != 0 : builder.HasManagedFrame(node);

        /// <summary>True when the innermost frame is managed code, not a native module's.</summary>
        public bool LeafIsManaged(int node) => node != 0 && !builder.IsNative(builder.Stacks.Frame(node));

        public int Node(CallStackIndex index)
        {
            if (index == CallStackIndex.Invalid || (int)index >= _nodes.Length) return 0;
            var current = index;
            while (current != CallStackIndex.Invalid && _nodes[(int)current] < 0)
            {
                _pending.Push(current);
                current = log.CallStacks.Caller(current);
            }
            int node = current == CallStackIndex.Invalid ? 0 : _nodes[(int)current];
            while (_pending.Count > 0)
            {
                var next = _pending.Pop();
                int frame = Frame(log.CallStacks.CodeAddressIndex(next));
                node = native ? builder.Push(node, frame) : builder.Stack(node, frame);
                _nodes[(int)next] = node;
            }
            // Whether names are missing is judged by the innermost frame that should have one. A stack of native frames
            // only says nothing either way.
            int named = node;
            while (native && named > 0 && builder.IsNative(builder.Stacks.Frame(named))) named = builder.Stacks.Parent(named);
            if (named > 0)
            {
                if (_unresolvedFrames.Contains(builder.Stacks.Frame(named))) _unresolvedLeaves++; else _resolvedLeaves++;
            }
            else if (!native) _resolvedLeaves++;
            return node;
        }

        /// <summary>The method that asked for a lock: the innermost frame that is not the lock's own machinery.</summary>
        public string CallSite(int node)
        {
            for (int current = node; current > 0; current = builder.Stacks.Parent(current))
            {
                int frame = builder.Stacks.Frame(current);
                if (builder.IsNative(frame)) continue;
                string name = builder.FrameName(frame);
                if (!name.StartsWith("System.Threading.", StringComparison.Ordinal)) return TraceModelBuilder.ShortName(name);
            }
            return "unknown code";
        }

        private int Frame(CodeAddressIndex address)
        {
            var method = log.CodeAddresses.MethodIndex(address);
            if (method != MethodIndex.Invalid && (int)method < _methodFrames.Length)
            {
                if (_methodFrames[(int)method] >= 0) return _methodFrames[(int)method];
                var module = log.CodeAddresses.ModuleFile(address);
                // Precompiled framework code runs from a native image (mscorlib.ni.dll); the method belongs to the assembly it was compiled from.
                if (native && log.CodeAddresses.Methods.MethodModuleFileIndex(method) is var owner && owner != ModuleFileIndex.Invalid) module = log.CodeAddresses.ModuleFiles[owner] ?? module;
                if (native && module?.ManagedModule is { } assembly) module = assembly;
                string path = module?.FilePath ?? "";
                if (RuntimeDirectory is null && path.Replace('\\', '/').Contains("/Microsoft.NETCore.App/", StringComparison.OrdinalIgnoreCase)) RuntimeDirectory = path;
                return _methodFrames[(int)method] = builder.Frame(log.CodeAddresses.Methods.FullMethodName(method) ?? "?", AssemblyName(module?.Name ?? ""), path);
            }
            var file = log.CodeAddresses.ModuleFile(address);
            // A native image of a managed assembly is managed code: an address in it without a name is a method the runtime did not describe.
            if (native && file is not null && file.ManagedModule is null && !file.Name.EndsWith(".ni", StringComparison.OrdinalIgnoreCase))
                return builder.NativeFrame(FileName(file), file.FilePath ?? "");
            string name = file is null ? "[code without a name]" : "[code without a name in " + file.Name + "]";
            if (!_unresolved.TryGetValue(name, out int frame))
            {
                _unresolved[name] = frame = builder.Frame(name, "", file?.FilePath ?? "");
                _unresolvedFrames.Add(frame);
            }
            return frame;
        }

        private static string AssemblyName(string module) => module.EndsWith(".ni", StringComparison.OrdinalIgnoreCase) ? module[..^3] : module;

        private static string FileName(TraceModuleFile file)
        {
            string path = file.FilePath ?? "";
            int slash = path.LastIndexOfAny(['\\', '/']);
            string name = slash >= 0 ? path[(slash + 1)..] : path;
            return name.Length == 0 ? file.Name : name;
        }

        private static int[] NewFilled(int count)
        {
            var array = new int[count];
            Array.Fill(array, -1);
            return array;
        }
    }
}
