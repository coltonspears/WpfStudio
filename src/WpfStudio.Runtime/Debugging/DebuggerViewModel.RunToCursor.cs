using System.IO;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// Run to cursor: a breakpoint of the debugger's own on one line, sent with that file's breakpoints, never listed or
/// saved, and withdrawn at the next stop wherever it is, or when the session ends.
/// </summary>
public sealed partial class DebuggerViewModel
{
    private readonly RunToCursor runToCursor = new();

    /// <summary>The line Run to cursor is heading for; null when it is not running to one.</summary>
    public RunToCursorTarget? RunToCursorTarget => runToCursor.Target;

    /// <summary>
    /// Runs to a line. Paused, the program continues to it; running, it stops when it gets there. Returns false when no
    /// session is active: the caller starts debugging, and the session it starts stops at the line. A start that fails
    /// or is cancelled should call <see cref="CancelRunToCursor"/>, or the next start would stop there too.
    /// </summary>
    public async Task<bool> RunToCursorAsync(string path, int line)
    {
        if (line < 1) return true;
        path = Path.GetFullPath(path);
        var replaced = runToCursor.Start(path, line);
        var target = runToCursor.Target;
        if (!IsActive) return false;
        await GuardAsync(async () =>
        {
            if (replaced is not null && !replaced.IsIn(path)) await ApplyFileBreakpointsAsync(replaced.Path);
            await ApplyFileBreakpointsAsync(path);
            // A stop or another Run to cursor while the breakpoints were being sent has moved on from this one.
            if (!IsStopped || !ReferenceEquals(runToCursor.Target, target)) return;
            var version = stopVersion;
            await session.ContinueAsync(threadId);
            // The stop at the line can be handled before this answer is: then the program is paused there already.
            if (version == stopVersion)
            {
                IsStopped = false;
                Status = $"Running to line {line} of {Path.GetFileName(path)}";
            }
        });
        return true;
    }

    /// <summary>Forgets a line Run to cursor was to start a session at. A session that is running keeps it.</summary>
    public void CancelRunToCursor()
    {
        if (!IsActive) runToCursor.Finish();
    }

    private SourceBreakpoint[] StartingBreakpoints()
    {
        var models = store.ToModels();
        return runToCursor.Target is { } target && RunToCursorBreakpointIn(target.Path, store.EnabledIn(target.Path)) is { } temporary ? [.. models, temporary] : models;
    }

    private IEnumerable<string> BreakpointFiles() =>
        runToCursor.Target is { } target ? store.Files.Append(target.Path).Distinct(StringComparer.OrdinalIgnoreCase) : store.Files;

    /// <summary>The breakpoint to add to a file's own for Run to cursor; null when the file is not its target, or a breakpoint without a condition already stops on that line.</summary>
    private SourceBreakpoint? RunToCursorBreakpointIn(string path, IReadOnlyList<BreakpointViewModel> enabled) =>
        runToCursor.Target is { } target && runToCursor.NeedsOwnBreakpoint(path, enabled.Where(item => item.Condition.Length == 0).Select(item => item.Line))
            ? new SourceBreakpoint(target.Path, target.Line) : null;

    /// <summary>Records where the adapter put the target's breakpoint, or the user's breakpoint standing in for it.</summary>
    private void BindRunToCursor(string path, IReadOnlyList<BreakpointViewModel> enabled, DapBreakpoint? own)
    {
        if (runToCursor.Target is not { } target || !target.IsIn(path)) return;
        if (own is not null) runToCursor.Bound(own.Id, own.Line, own.Verified);
        else if (enabled.FirstOrDefault(item => item.Line == target.Line && item.Condition.Length == 0) is { } standIn)
            runToCursor.Bound(standIn.AdapterId, standIn.BoundLine ?? 0, standIn.Status == "Bound");
    }

    /// <summary>Any stop that is shown ends Run to cursor: at its line it arrived, anywhere else it gave way, as in Visual Studio.</summary>
    private void EndRunToCursor(DapStopped stopped)
    {
        if (runToCursor.Finish() is not { } finished) return;
        if (finished.AdapterId is { } id && stopped.HitBreakpointIds.Contains(id)) Status = $"Paused · reached line {finished.Line}";
        _ = GuardAsync(() => ApplyFileBreakpointsAsync(finished.Path));
    }
}
