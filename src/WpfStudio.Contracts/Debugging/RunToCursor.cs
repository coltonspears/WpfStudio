namespace WpfStudio.Contracts.Debugging;

/// <summary>The line Run to cursor is heading for, and what the adapter said about the breakpoint set there.</summary>
public sealed class RunToCursorTarget(string path, int line)
{
    public string Path { get; } = path;
    public int Line { get; } = line;
    /// <summary>The adapter's id for the breakpoint, when it gave one.</summary>
    public int? AdapterId { get; internal set; }
    /// <summary>The line the adapter bound it to; a line without code binds to the next statement.</summary>
    public int? BoundLine { get; internal set; }
    /// <summary>False until the adapter has a place for it, which for code not loaded yet comes later or never.</summary>
    public bool Verified { get; internal set; }

    public bool IsIn(string? path) => string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);

    /// <summary>The program is on the line asked for, or on the one the adapter bound it to.</summary>
    public bool IsAt(string? path, int line) => IsIn(path) && line > 0 && (line == Line || line == BoundLine);
}

/// <summary>
/// The temporary breakpoint behind Run to cursor. There is at most one. It is sent to the adapter with the file's own
/// breakpoints, is not one of them (so it is never listed or saved), and ends when the program stops anywhere that is
/// shown, or when the session ends. Whoever ends it sends the file's breakpoints again without it.
/// </summary>
public sealed class RunToCursor
{
    public RunToCursorTarget? Target { get; private set; }

    /// <summary>Heads for a line. Returns the target this replaces, whose file must be sent again if it is another file.</summary>
    public RunToCursorTarget? Start(string path, int line)
    {
        var replaced = Target;
        Target = new(path, line);
        return replaced;
    }

    /// <summary>
    /// True when the file's breakpoints need one more entry for the target. A breakpoint of the user's that is enabled on
    /// the same line already stops there, and two on one line would be answered as one.
    /// </summary>
    public bool NeedsOwnBreakpoint(string? path, IEnumerable<int> enabledLines) => Target is { } target && target.IsIn(path) && !enabledLines.Contains(target.Line);

    /// <summary>Records the adapter's answer for the target's breakpoint, or for the user's breakpoint standing in for it.</summary>
    public void Bound(int? adapterId, int boundLine, bool verified)
    {
        if (Target is not { } target) return;
        target.AdapterId = adapterId;
        target.BoundLine = boundLine > 0 ? boundLine : null;
        target.Verified = verified;
    }

    /// <summary>True when a stop is the target's: by the adapter's breakpoint id when the stop names ids, and otherwise by the line the top frame is on.</summary>
    public bool IsReached(string? path, int line, IReadOnlySet<int> hitBreakpointIds) =>
        Target is { } target && (target.AdapterId is { } id && hitBreakpointIds.Contains(id) || target.IsAt(path, line));

    /// <summary>Ends the run. Returns the target whose breakpoint must be withdrawn from the adapter, or null when there was none.</summary>
    public RunToCursorTarget? Finish()
    {
        var finished = Target;
        Target = null;
        return finished;
    }
}
