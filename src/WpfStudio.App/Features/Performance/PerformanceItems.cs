using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Performance;

/// <summary>A recording that is running, as the bar above the views shows it.</summary>
public sealed partial class RecordingItem(TraceRecordingStatus status) : ObservableObject
{
    public string Id { get; } = status.RecordingId;
    public string Title { get; } = $"{status.ProcessName} · PID {status.ProcessId}";

    [ObservableProperty]
    public partial string Elapsed { get; set; } = "0:00";

    [ObservableProperty]
    public partial string Size { get; set; } = "";

    [ObservableProperty]
    public partial string Counters { get; set; } = "";

    [ObservableProperty]
    public partial bool TargetExited { get; set; }

    /// <summary>Stopping reads the whole trace, which can take a while; the row says so instead of looking stuck.</summary>
    [ObservableProperty]
    public partial bool IsStopping { get; set; }

    public void Update(TraceRecordingStatus status)
    {
        var elapsed = TimeSpan.FromSeconds(status.ElapsedSeconds);
        Elapsed = elapsed.TotalHours >= 1 ? elapsed.ToString(@"h\:mm\:ss") : elapsed.ToString(@"m\:ss");
        Size = Profiling.MemorySize.Format(status.BytesWritten);
        TargetExited = status.TargetExited;
        Counters = string.Join("   ", status.Counters.Where(counter => Shown.Contains(counter.Name)).OrderBy(counter => Array.IndexOf(Shown, counter.Name)).Select(Text));
    }

    private static readonly string[] Shown = ["cpu-usage", "gc-heap-size", "threadpool-thread-count", "exception-count", "monitor-lock-contention-count"];

    private static string Text(TraceCounterValue counter) => counter.Name switch
    {
        "cpu-usage" => $"CPU {counter.Value:0}%",
        "gc-heap-size" => $"GC heap {counter.Value:0} MB",
        "threadpool-thread-count" => $"{counter.Value:0} pool threads",
        "exception-count" => $"{counter.Value:0} exceptions/s",
        "monitor-lock-contention-count" => $"{counter.Value:0} lock waits/s",
        _ => $"{counter.DisplayName} {counter.Value:0.#} {counter.Unit}",
    };
}

/// <summary>An open trace in the switcher.</summary>
public sealed record TraceTab(string SessionId, string Title, string Detail, string Path);

/// <summary>A headline number on the overview. Tone is Accent, Success, Warning, Danger or empty.</summary>
public sealed record TraceKpi(string Label, string Value, string Detail, string Tone = "");

public sealed record TraceFindingRow(TraceFinding Finding, IReadOnlyList<TraceFindingItemRow> Items)
{
    public string Title => Finding.Title;
    public string Summary => Finding.Summary;
    public string Guidance => Finding.Guidance;
    public string Severity => Finding.Severity;
    public string Category => Finding.Category;
    public string Icon => Finding.Severity is "High" ? "Error" : Finding.Severity is "Medium" ? "Warning" : Finding.Severity is "Low" ? "Bulb" : "Info";
}

/// <summary>One piece of evidence under a finding; choosing it takes the views to that time, thread and method.</summary>
public sealed record TraceFindingItemRow(TraceFindingItem Item, string ValueText)
{
    public string Label => Item.Label;
    public string Detail => Item.Detail;
    public bool CanShow => Item.EndMs > Item.StartMs || Item.FrameId is not null || Item.EventId is not null;
}

public sealed record ThreadRow(TraceThreadSummary Thread, double Longest)
{
    public int ThreadId => Thread.ThreadId;
    public string Name => Thread.Name;
    public string Kind => Thread.Kind;
    public string Running => TraceFormat.Ms(Thread.RunningMs);
    public string Native => TraceFormat.Ms(Thread.NativeMs);
    public string Blocked => TraceFormat.Ms(Thread.BlockedMs);
    public string Idle => TraceFormat.Ms(Thread.IdleMs);
    public double ActiveRatio => Longest <= 0 ? 0 : (Thread.RunningMs + Thread.NativeMs) / Longest;
    public double BlockedRatio => Longest <= 0 ? 0 : Thread.BlockedMs / Longest;
}

public sealed record ModuleRow(string Module, string Value, double Ratio, bool IsUserCode);

public sealed record HotPathRow(TraceHotPathStep Step, int Depth)
{
    private readonly (string Short, string Namespace, string Simple) _name = TraceFormat.Name(Step.Method);
    public string Name => _name.Short;
    public string Detail => _name.Namespace.Length > 0 ? _name.Namespace : Step.Module;
    public string Inclusive => TraceFormat.Ms(Step.InclusiveMs);
    public string Share => TraceFormat.Percent(Step.Share);
    public double Ratio => Step.Share;
    public System.Windows.Thickness Indent => new(Math.Min(Depth, 24) * 10, 0, 0, 0);
    public int FrameId => Step.FrameId;
}

/// <summary>A method in the hot spot list or as a caller or callee of the inspected method.</summary>
public sealed record MethodRow(int FrameId, string Method, string Module, double Self, double Inclusive, double SelfShare, double InclusiveShare, bool IsUserCode, string Unit)
{
    private readonly (string Short, string Namespace, string Simple) _name = TraceFormat.Name(Method);
    public string Name => _name.Short;
    public string Detail => _name.Namespace.Length > 0 && _name.Namespace != Module ? _name.Namespace + " · " + Module : Module;
    public string SelfText => TraceFormat.Value(Self, Unit);
    public string InclusiveText => TraceFormat.Value(Inclusive, Unit);
    public string SelfPercent => TraceFormat.Percent(SelfShare);
    public string InclusivePercent => TraceFormat.Percent(InclusiveShare);
    public string ToolTip => $"{Method}\n{Module}\nSelf {SelfText} ({SelfPercent}) · Total {InclusiveText} ({InclusivePercent})";
}

/// <summary>A row of the call tree. Children arrive when the row is first expanded.</summary>
public sealed partial class CallTreeRow(TraceCallTreeNode node, int depth, string unit) : ObservableObject
{
    private readonly (string Short, string Namespace, string Simple) _name = TraceFormat.Name(node.Method);
    public TraceCallTreeNode Node { get; } = node;
    public int Depth { get; } = depth;
    public int NodeId => Node.NodeId;
    public int FrameId => Node.FrameId;
    public string Name => _name.Short;
    public string Detail => _name.Namespace.Length > 0 ? _name.Namespace : Node.Module;
    public bool IsUserCode => Node.IsUserCode;
    public bool HasChildren => Node.ChildCount > 0;
    public string Inclusive => TraceFormat.Value(Node.Inclusive, unit);
    public string Self => Node.Self <= 0 ? "" : TraceFormat.Value(Node.Self, unit);
    public string Share => TraceFormat.Percent(Node.Share);
    public double Ratio => Node.Share;
    public System.Windows.Thickness Indent => new(Depth * 14, 0, 0, 0);
    public string ToolTip => $"{Node.Method}\n{Node.Module}\nTotal {Inclusive} ({Share})" + (Node.Self > 0 ? $" · Self {Self}" : "");

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }
}

public sealed record TraceEventItem(TraceEventRow Row, string ThreadName)
{
    public int EventId => Row.EventId;
    public string Kind => TraceFormat.Kind(Row.Kind);
    public string Time => TraceFormat.Time(Row.TimeMs);
    public string Duration => Row.DurationMs > 0 ? TraceFormat.Ms(Row.DurationMs) : Row.Value > 0 ? Profiling.MemorySize.Format((long)Row.Value) : "";
    public string Title => Row.Title;
    public string Detail => Row.Detail;
    public int ColorIndex => TraceEventColors.Index(Row.Kind);
}

public sealed record TraceEventGroupItem(TraceEventGroup Group, double Longest)
{
    public string Kind => TraceFormat.Kind(Group.Kind);
    public string Title => Group.Title;
    public string Count => TraceFormat.Count(Group.Count);
    public string Total => Group.TotalMs > 0 ? TraceFormat.Ms(Group.TotalMs) : Group.Value > 0 ? Profiling.MemorySize.Format((long)Group.Value) : "";
    public string Average => Group.TotalMs > 0 ? TraceFormat.Ms(Group.AverageMs) : "";
    public string P95 => Group.TotalMs > 0 ? TraceFormat.Ms(Group.P95Ms) : "";
    public string Max => Group.TotalMs > 0 ? TraceFormat.Ms(Group.MaxMs) : "";
    public double Ratio => Longest <= 0 ? 0 : (Group.TotalMs > 0 ? Group.TotalMs : Group.Value) / Longest;
    public int ColorIndex => TraceEventColors.Index(Group.Kind);
}

public sealed record TracePropertyRow(string Name, string Value);

public sealed record TraceDeltaRow(TraceMethodDelta Delta, string Unit, double Largest)
{
    private readonly (string Short, string Namespace, string Simple) _name = TraceFormat.Name(Delta.Method);
    public string Name => _name.Short;
    public string Detail => _name.Namespace.Length > 0 && _name.Namespace != Delta.Module ? _name.Namespace + " · " + Delta.Module : Delta.Module;
    public double Change => Delta.Self - Delta.BaselineSelf;
    public string ChangeText => TraceFormat.Signed(Change, Unit);
    public string Before => TraceFormat.Value(Delta.BaselineSelf, Unit);
    public string After => TraceFormat.Value(Delta.Self, Unit);
    public string Status => Delta.BaselineFrameId is null ? "new" : Delta.FrameId is null ? "gone" : "";
    public bool IsSlower => Change > 0;
    /// <summary>Signed, −1 to 1, for a bar that grows right when slower and left when faster.</summary>
    public double Ratio => Largest <= 0 ? 0 : Change / Largest;
}

/// <summary>A choice in a filter drop-down.</summary>
public sealed record TraceChoice<T>(string Label, T Value, string Hint = "");

/// <summary>Which chart colour stands for which thread state, in the timeline, the state bar and their legend.</summary>
public static class TraceColors
{
    /// <summary>An index into the Chart1…Chart8 brushes; -1 is the neutral colour of plain waiting and idling.</summary>
    public static int StateIndex(TraceThreadState state) => state switch
    {
        TraceThreadState.Running => 2, TraceThreadState.Native => 0, TraceThreadState.Lock => 7, TraceThreadState.Sleep => 6,
        TraceThreadState.Io => 3, TraceThreadState.BlockedOnTask => 1, _ => -1,
    };
}

/// <summary>Which chart colour stands for which kind of event, everywhere events are drawn.</summary>
public static class TraceEventColors
{
    /// <summary>An index into the Chart1…Chart8 brushes.</summary>
    public static int Index(TraceEventKind kind) => kind switch
    {
        TraceEventKind.GarbageCollection => 3, TraceEventKind.Exception => 7, TraceEventKind.Contention => 1, TraceEventKind.Jit => 6,
        TraceEventKind.Allocation => 4, TraceEventKind.Span => 0, TraceEventKind.Custom => 2, TraceEventKind.ThreadPool => 5, TraceEventKind.UiFreeze => 7, _ => -1,
    };
}
