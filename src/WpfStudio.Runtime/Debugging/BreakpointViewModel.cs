using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.Runtime.Debugging;

public sealed partial class BreakpointViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Place))]
    public required partial string Path { get; set; }

    /// <summary>The line in the text as it is now: edits above it move it. The debugger knows it as <see cref="ProgramLine"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Place))]
    public required partial int Line { get; set; }

    /// <summary>The file's name and the line, as lists show it.</summary>
    public string Place => $"{System.IO.Path.GetFileName(Path)}:{Line}";

    /// <summary>How far edits moved the line since the running program was built; 0 while none runs.</summary>
    private int Moved { get; set; }

    /// <summary>The line in the text the running program was built from.</summary>
    public int ProgramLine => Line - Moved;

    [ObservableProperty] public partial string Condition { get; set; } = "";
    [ObservableProperty] public partial bool Enabled { get; set; } = true;
    [ObservableProperty] public partial string Status { get; set; } = "Pending";
    /// <summary>Breaks by hit count, for example 5, &gt;=5 or %5. Empty breaks on every hit.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] public partial string HitCondition { get; set; } = "";
    /// <summary>A tracepoint message. When set, a hit writes the message to Output and execution continues.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary), nameof(IsTracepoint))] public partial string LogMessage { get; set; } = "";
    /// <summary>Hits counted in the current session, after any condition was true.</summary>
    [ObservableProperty] public partial int HitCount { get; set; }
    /// <summary>The adapter's identifier and resolved line; a breakpoint can bind to the next statement. The line moves with <see cref="Line"/>.</summary>
    public int? AdapterId { get; set; }
    public int? BoundLine { get; set; }

    /// <summary>The resolved line as the running program knows it.</summary>
    public int? BoundProgramLine => BoundLine - Moved;
    public bool IsTracepoint => LogMessage.Length > 0;
    public bool HasClientBehavior => HitCondition.Length > 0 || LogMessage.Length > 0;
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (HitCondition.Length > 0) parts.Add(WpfStudio.Contracts.HitCondition.TryParse(HitCondition, out var hit, out _) ? "Breaks " + hit.Describe() : "Invalid hit count");
            if (LogMessage.Length > 0) parts.Add("Logs: " + LogMessage);
            return string.Join(" · ", parts);
        }
    }
    /// <summary>The adapter's answer to setBreakpoints.</summary>
    public void Apply(DapBreakpoint answer)
    {
        Status = answer.Verified ? "Bound" : answer.Message ?? "Unbound · symbols not loaded";
        AdapterId = answer.Id;
        BoundLine = answer.Line is > 0 and var bound ? bound + Moved : null;
    }
    /// <summary>A later <c>breakpoint</c> event, which only says what changed.</summary>
    public void ApplyChange(DapBreakpoint changed)
    {
        Status = changed.Verified ? "Bound" : changed.Message ?? "Unbound";
        if (changed.Line > 0) BoundLine = changed.Line + Moved;
    }

    /// <summary>Takes the breakpoint to where an edit took its line. A program that is running goes on knowing it by its old line.</summary>
    internal void MoveTo(int line, bool running)
    {
        int by = line - Line;
        if (running) Moved += by;
        BoundLine += by;
        Line = line;
    }

    /// <summary>The running program has the breakpoint's line somewhere else than the text does.</summary>
    internal void PlaceInProgram(int line) => Moved = Line - line;

    /// <summary>The program ended or is about to be built again, from the text as it is now.</summary>
    internal void ForgetProgram() => Moved = 0;

    public SourceBreakpoint ToModel() => new(Path, Line, Condition, Enabled, HitCondition.Length == 0 ? null : HitCondition, LogMessage.Length == 0 ? null : LogMessage);

    /// <summary>The breakpoint as the debugger is asked for it.</summary>
    internal SourceBreakpoint ToRequest() => ToModel() with { Line = ProgramLine };
}
