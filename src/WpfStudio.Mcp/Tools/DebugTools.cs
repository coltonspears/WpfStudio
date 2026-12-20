using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

public enum DebugRunState { NotRunning, Running, Stopped }

public enum DebugStepKind { Over, Into, Out }

/// <param name="Index">0 is the frame the program stopped in; higher ones are its callers.</param>
public sealed record StudioFrame(int Index, string Name, string? Path, int Line);

/// <param name="Reference">Non-zero when the value has members or elements to read; valid until the program runs again.</param>
public sealed record StudioVariable(string Name, string Value, string? Type, int Reference);

/// <summary>What the debugger is doing, and where the program stands when it is stopped.</summary>
/// <param name="Status">The debugger pane's own status line.</param>
/// <param name="Reason">Why the program stopped: breakpoint, step, exception, pause, entry.</param>
/// <param name="Exception">The exception the program stopped on: its type, message and details.</param>
/// <param name="Frames">The stack of the stopped thread, innermost first.</param>
/// <param name="FrameIndex">The frame <paramref name="Locals"/> belong to.</param>
/// <param name="Error">What the debugger last reported as failed.</param>
public sealed record StudioDebugState(DebugRunState State, string Status, string? Reason = null, string? Exception = null, int? ThreadId = null, string? ThreadName = null,
    IReadOnlyList<StudioFrame>? Frames = null, int FrameIndex = 0, IReadOnlyList<StudioVariable>? Locals = null, bool LocalsTruncated = false, string? Error = null);

/// <param name="HitCount">When to break by number of hits: 5, >=5 or %5. Null breaks on every hit.</param>
/// <param name="LogMessage">A tracepoint: the message is written to the debugger's output and the program goes on.</param>
/// <param name="Status">Pending before a session, then Bound or why the debugger could not place it.</param>
/// <param name="BoundLine">The line the debugger placed it on, which can be the next statement.</param>
public sealed record StudioBreakpoint(string Path, int Line, bool Enabled, string Status, string? Condition = null, string? HitCount = null, string? LogMessage = null, int? BoundLine = null, int Hits = 0);

public sealed record StudioEvaluation(string Value, string? Type, int Reference);

/// <summary>A breakpoint to add, or the fields to change on the one already on that line.</summary>
/// <param name="Enabled">Null leaves an existing breakpoint as it is; a new one is enabled.</param>
/// <param name="Condition">Null leaves it as it is; empty removes it.</param>
/// <param name="HitCount">Null leaves it as it is; empty removes it.</param>
/// <param name="LogMessage">Null leaves it as it is; empty removes it.</param>
public sealed record BreakpointChange(string Path, int Line, bool? Enabled = null, string? Condition = null, string? HitCount = null, string? LogMessage = null)
{
    /// <summary>
    /// The breakpoint once this change is made to <paramref name="existing"/>, or a new one when there is none: what the
    /// change leaves out stays as it was. Empty texts mean no condition, rule or message.
    /// </summary>
    public StudioBreakpoint AppliedTo(StudioBreakpoint? existing) => new(Path, Line, Enabled ?? existing?.Enabled ?? true, existing?.Status ?? "",
        Condition ?? existing?.Condition ?? "", HitCount ?? existing?.HitCount ?? "", LogMessage ?? existing?.LogMessage ?? "", existing?.BoundLine, existing?.Hits ?? 0);
}

/// <param name="AlreadyThere">The line had a breakpoint before; only the fields given were changed.</param>
public sealed record BreakpointSet(StudioBreakpoint Breakpoint, bool AlreadyThere);

public enum DebugStopOutcome
{
    /// <summary>Nothing was being debugged.</summary>
    NothingToStop,
    /// <summary>The session and the program the debugger started are ended.</summary>
    Ended,
    /// <summary>The debugger let go of a process it was attached to, which keeps running.</summary>
    Detached,
}

/// <summary>
/// The IDE's debugger. Every member may be called from any thread. Members throw <see cref="InvalidOperationException"/>
/// with a sentence for the model when the debugger is in no state to do what was asked.
/// </summary>
public interface IDebugHost
{
    Task<StudioDebugState> GetStateAsync(int frame, int maxFrames, int maxLocals, CancellationToken cancellationToken);
    /// <summary>The members or elements of a value, by the reference a variable or an evaluation carried.</summary>
    Task<IReadOnlyList<StudioVariable>> GetVariablesAsync(int reference, int start, int count, CancellationToken cancellationToken);
    Task<IReadOnlyList<StudioBreakpoint>> GetBreakpointsAsync(CancellationToken cancellationToken);
    /// <summary>Adds the breakpoint, or changes only the given fields of the one already on that line, and tells a running session.</summary>
    Task<BreakpointSet> SetBreakpointAsync(BreakpointChange change, CancellationToken cancellationToken);
    /// <summary>False when there was none on that line.</summary>
    Task<bool> RemoveBreakpointAsync(string path, int line, CancellationToken cancellationToken);
    Task ContinueAsync(CancellationToken cancellationToken);
    Task StepAsync(DebugStepKind kind, CancellationToken cancellationToken);
    Task PauseAsync(CancellationToken cancellationToken);
    /// <summary>Ends the session and the program it started, or detaches from a process it attached to, which keeps running.</summary>
    Task<DebugStopOutcome> StopAsync(CancellationToken cancellationToken);
    Task<StudioEvaluation> EvaluateAsync(string expression, int frame, CancellationToken cancellationToken);
    /// <summary>Saves (when <paramref name="saveDocuments"/>), builds the startup project and starts it under the debugger; returns when it runs.</summary>
    /// <param name="saveDocuments">The user lets tools save open documents; without it the start is refused while one has unsaved edits.</param>
    Task StartAsync(bool saveDocuments, IProgress<StudioProgress> progress, CancellationToken cancellationToken);
    /// <summary>Returns when the program stopped or the session ended, or after <paramref name="wait"/>.</summary>
    Task WaitForStopAsync(TimeSpan wait, CancellationToken cancellationToken);
}

/// <param name="Index">Pass it as frame to debug_state or debug_evaluate.</param>
/// <param name="Line">1-based.</param>
public sealed record DebugFrameRow(int Index, string Name, string? Path = null, int? Line = null);

/// <param name="Reference">Present when the value has members or elements: pass it to debug_variables. It is valid until the program runs again.</param>
public sealed record DebugVariableRow(string Name, string Value, string? Type = null, int? Reference = null);

/// <param name="State">not_running: nothing is being debugged. running: the program runs and has no place to show. stopped: it is paused where frames say.</param>
/// <param name="Reason">Why it stopped: breakpoint, step, exception, pause or entry.</param>
/// <param name="Frames">The call stack of the stopped thread, innermost first.</param>
/// <param name="Frame">The frame the locals belong to.</param>
public sealed record DebugState(DebugRunState State, string Status, string? Reason = null, string? Exception = null, int? ThreadId = null, string? Thread = null,
    IReadOnlyList<DebugFrameRow>? Frames = null, int? Frame = null, IReadOnlyList<DebugVariableRow>? Locals = null, bool? LocalsTruncated = null, string? Error = null, string? Note = null);

public sealed record DebugVariables(IReadOnlyList<DebugVariableRow> Variables, int? NextOffset = null, string? Note = null);

/// <param name="Line">1-based.</param>
/// <param name="Status">Pending while nothing is being debugged; Bound once the debugger placed it; otherwise why it could not.</param>
/// <param name="BoundLine">Where the debugger placed it, when that is another line.</param>
/// <param name="Hits">How often it was hit in this session.</param>
public sealed record BreakpointRow(string Path, int Line, bool Enabled, string Status, string? Condition = null, string? HitCount = null, string? LogMessage = null, int? BoundLine = null, int? Hits = null);

/// <param name="AlreadyThere">The line had a breakpoint before this call: only the fields passed were changed.</param>
public sealed record BreakpointSetResult(BreakpointRow Breakpoint, bool AlreadyThere, string? Note = null);

public sealed record BreakpointList(int Total, IReadOnlyList<BreakpointRow> Breakpoints, int? NextOffset = null, string? Note = null);

public sealed record DebugValue(string Expression, string Value, string? Type = null, int? Reference = null, string? Note = null);

/// <summary>Driving the IDE's debugger for .NET 5 and later.</summary>
public sealed class DebugToolProvider(IDebugHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "debug";
    public string Title => "Debugger";
    public string Summary => "Set breakpoints, start the startup project under the debugger, step, and read the call stack, variables and expressions where it stops.";

    public string Instructions =>
        """
        The debugger is the IDE's own, for .NET 5 and later programs: what you set and step, the user sees in the editor and the Debugger pane.
        To look at a failure: debug_set_breakpoint where it starts, then debug_start (or ask the user to press F5 when you are not allowed to start programs, or to debug the failing test from the Tests pane). debug_start, debug_continue and debug_step return the state after a short wait; when it is still running, call debug_state later.
        When state is stopped: frames is the call stack with file and line, locals belong to the chosen frame, a variable with a reference opens with debug_variables, and debug_evaluate computes an expression in a frame. References and frames are valid only until the program runs again.
        Leave the session as you found it: debug_stop a program you started, and remove the breakpoints you set. A breakpoint that was already on a line is the user's: debug_set_breakpoint changes only what you pass on it, and debug_remove_breakpoint leaves it unless the user asked you to remove it.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new DebugTools(host, studio, options));
}

internal sealed class DebugTools(IDebugHost host, IStudioHost studio, StudioMcpOptions options)
{
    private const int MostValue = 600;

    [McpServerTool(Name = "debug_state", Title = "What the debugger is doing", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Says whether a program is being debugged and whether it runs or is stopped. When stopped: why (breakpoint, step, exception, pause), the exception's type and message, the stopped thread, its call stack with file and line, and the local variables of one frame, one level deep. A variable with a reference has members: debug_variables reads them. Use it after debug_start, debug_continue or debug_step reported running, and to look at another frame of the stack.")]
    public async Task<DebugState> State(
        [Description("Which frame's locals to return: an index from frames, 0 for where the program stopped.")] int frame = 0,
        [Description("At most this many stack frames, 1 to 100.")] int maxFrames = 20,
        [Description("At most this many local variables, 1 to 200.")] int maxLocals = 60,
        CancellationToken cancellationToken = default)
    {
        if (frame < 0) throw new McpException("frame is an index from frames, starting at 0.");
        return State(await host.GetStateAsync(frame, Math.Clamp(maxFrames, 1, 100), Math.Clamp(maxLocals, 1, 200), cancellationToken).ConfigureAwait(false));
    }

    [McpServerTool(Name = "debug_variables", Title = "Members of a variable", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the members of an object or the elements of a collection, one level deep, by the reference that a variable from debug_state, debug_variables or debug_evaluate carried. References are valid only while the program stays stopped at the same place. Use it to look inside a local that debug_state shows only as a type name.")]
    public async Task<DebugVariables> Variables(
        [Description("The reference of a variable, from debug_state, debug_variables or debug_evaluate.")] int reference,
        [Description("Skip this many members; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many members, 1 to 200.")] int limit = 60,
        CancellationToken cancellationToken = default)
    {
        if (reference <= 0) throw new McpException("reference comes from a variable that has one, in debug_state, debug_variables or debug_evaluate. A variable without a reference has no members.");
        if (offset < 0) throw new McpException("offset starts at 0.");
        limit = Math.Clamp(limit, 1, 200);
        var variables = await host.GetVariablesAsync(reference, offset, limit, cancellationToken).ConfigureAwait(false);
        return new([.. variables.Take(limit).Select(Variable)], variables.Count >= limit ? offset + limit : null, variables.Count == 0 ? (offset == 0 ? "The value has no members." : "There are no more members.") : null);
    }

    [McpServerTool(Name = "debug_breakpoints", Title = "List breakpoints", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the breakpoints of the open solution, the user's and yours: file, line, whether enabled, condition, hit count rule, tracepoint message, and during a session whether the debugger could place it (Bound) and how often it was hit. Use it before setting breakpoints, and afterwards to remove the ones you added.")]
    public async Task<BreakpointList> Breakpoints(
        [Description("Only breakpoints in this file: a full path, or one relative to the folder of the open solution.")] string? file = null,
        [Description("Skip this many; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many, 1 to 200.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        string? path = string.IsNullOrWhiteSpace(file) ? null : await ToolInput.FilePathAsync(studio, file, cancellationToken).ConfigureAwait(false);
        var all = (await host.GetBreakpointsAsync(cancellationToken).ConfigureAwait(false)).Where(b => path is null || ToolInput.SamePath(b.Path, path))
            .OrderBy(b => b.Path, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Line).ToArray();
        var (page, next) = ToolInput.Page(all, offset, limit, 200);
        return new(all.Length, [.. page.Select(Breakpoint)], next, all.Length == 0 ? "No breakpoint is set. debug_set_breakpoint sets one." : null);
    }

    [McpServerTool(Name = "debug_set_breakpoint", Title = "Set or change a breakpoint", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Sets a breakpoint on a line of a C# file: the user sees it in the editor's margin, and a running session gets it at once. When the line already has a breakpoint, only the fields you pass are changed, an empty text removes that field, and alreadyThere says so; such a breakpoint is usually the user's. Optionally with a condition (a C# expression that must be true), a hit count rule, or a log message that makes it a tracepoint which writes to the debugger's output and does not stop. The result's status says, during a session, whether the debugger could place it. Set breakpoints before debug_start to stop where a failure begins.")]
    public async Task<BreakpointSetResult> SetBreakpoint(
        [Description("A .cs file: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("1-based line with a statement on it.")] int line,
        [Description("Stop only when this C# expression is true, such as order.Total > 100. Omit to leave an existing condition; empty removes it.")] string? condition = null,
        [Description("Stop by number of hits: 5 (on the fifth), >=5 (from the fifth on) or %5 (every fifth). Omit to leave an existing rule; empty removes it.")] string? hitCount = null,
        [Description("Do not stop: write this text to the debugger's output instead. Expressions in braces are evaluated, such as Total is {order.Total}. Omit to leave an existing message; empty removes it.")] string? logMessage = null,
        [Description("false keeps the breakpoint but turns it off. Omit to leave an existing breakpoint as it is; a new one is on.")] bool? enabled = null,
        CancellationToken cancellationToken = default)
    {
        if (line < 1) throw new McpException("line is 1-based.");
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        if (!full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new McpException($"Breakpoints go in C# files, and {Path.GetFileName(full)} is not one.");
        if (!File.Exists(full)) throw new McpException($"There is no file at {full}.");
        hitCount = hitCount?.Trim();
        if (!string.IsNullOrEmpty(hitCount) && !HitCondition.TryParse(hitCount, out _, out string? error)) throw new McpException($"hitCount '{hitCount}' is not understood. {error}");
        var set = await host.SetBreakpointAsync(new(full, line, enabled, condition?.Trim(), hitCount, logMessage), cancellationToken).ConfigureAwait(false);
        string key = Key(full, line);
        if (!set.AlreadyThere) _added[key] = 0;
        string? note = !set.AlreadyThere ? null
            : _added.ContainsKey(key) ? "You had set this breakpoint before; only the fields you passed were changed."
            : "A breakpoint was already on this line, set by the user: only the fields you passed were changed. debug_remove_breakpoint leaves it in place.";
        return new(Breakpoint(set.Breakpoint), set.AlreadyThere, note);
    }

    /// <summary>The breakpoints added through this server since it started; only these are removed without force.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _added = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string path, int line) => Path.GetFullPath(path) + "|" + line;

    [McpServerTool(Name = "debug_remove_breakpoint", Title = "Remove a breakpoint", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Removes a breakpoint you added with debug_set_breakpoint, from the editor's margin and from a running session. Use it to take away your breakpoints once you are done. Any other breakpoint is the user's and is refused, unless you pass force because the user asked you to remove it.")]
    public async Task<Done> RemoveBreakpoint(
        [Description("The file of the breakpoint: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("Its 1-based line, as debug_breakpoints lists it.")] int line,
        [Description("Remove it even though you did not add it. Only when the user asked for it.")] bool force = false,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        string key = Key(full, line);
        if (!force && !_added.ContainsKey(key)
            && (await host.GetBreakpointsAsync(cancellationToken).ConfigureAwait(false)).Any(b => b.Line == line && ToolInput.SamePath(b.Path, full)))
            throw new McpException($"The breakpoint at {Path.GetFileName(full)} line {line} was not added by you, so it is the user's and was left in place. Pass force only when the user asked you to remove it.");
        bool removed = await host.RemoveBreakpointAsync(full, line, cancellationToken).ConfigureAwait(false);
        _added.TryRemove(key, out _);
        return new(removed
            ? $"The breakpoint at {Path.GetFileName(full)} line {line} is removed."
            : $"There was no breakpoint at {Path.GetFileName(full)} line {line}. debug_breakpoints lists what is set.");
    }

    [McpServerTool(Name = "debug_start", Title = "Start the startup project under the debugger", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Launch)]
    [Description("Builds the IDE's startup project and starts it under the debugger, with the breakpoints that are set. That runs the program as the user. It returns once the program runs, or has stopped at a breakpoint or an exception within waitMs, with the same result as debug_state. Unsaved documents are saved first when the user turned on 'Agents may save open documents'; otherwise the start is refused while a document has unsaved edits, naming them. Refused while a program is already being debugged, while a build or test run is going on, and for .NET Framework projects, which the debugger cannot debug.")]
    public async Task<DebugState> Start(
        [Description("After the start, wait up to this long for the program to stop at a breakpoint or an exception, 0 to 60000.")] int waitMs = 3000,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Wait(waitMs);
        await ToolInput.WithProgressAsync(async narration =>
        {
            await host.StartAsync(options.AllowSaveDocuments, narration, cancellationToken).ConfigureAwait(false);
            return true;
        }, progress, "Debug", cancellationToken).ConfigureAwait(false);
        return await AfterAsync(waitMs, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "debug_continue", Title = "Continue the stopped program", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Lets the stopped program run on, then waits up to waitMs for it to stop again at a breakpoint or an exception, and returns the same result as debug_state: stopped with the new place, running when it has not stopped yet, or not_running when the program ended. Use it to go from one breakpoint to the next.")]
    public async Task<DebugState> Continue(
        [Description("Wait up to this long for the next stop, 0 to 60000.")] int waitMs = 5000,
        CancellationToken cancellationToken = default)
    {
        Wait(waitMs);
        await host.ContinueAsync(cancellationToken).ConfigureAwait(false);
        return await AfterAsync(waitMs, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "debug_step", Title = "Step the stopped program", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Runs the stopped program one step and returns where it stands then, with the same result as debug_state: over runs the current line including the calls on it, into enters the method the line calls, out runs to the caller of the current method. Use it to follow the code line by line from a breakpoint and watch values change.")]
    public async Task<DebugState> Step(
        [Description("over (the next line), into (the called method) or out (back to the caller).")] DebugStepKind kind = DebugStepKind.Over,
        [Description("Wait up to this long for the step to finish, 0 to 60000. A step over a long call takes that call's time.")] int waitMs = 10000,
        CancellationToken cancellationToken = default)
    {
        Wait(waitMs);
        await host.StepAsync(kind, cancellationToken).ConfigureAwait(false);
        return await AfterAsync(waitMs, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "debug_pause", Title = "Pause the running program", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Pauses the program that is running under the debugger, wherever it is, and returns the same result as debug_state with the place it was stopped at. Use it to see what a program that hangs or loops is doing.")]
    public async Task<DebugState> Pause(CancellationToken cancellationToken)
    {
        await host.PauseAsync(cancellationToken).ConfigureAwait(false);
        return await AfterAsync(5000, cancellationToken).ConfigureAwait(false);
    }

    [McpServerTool(Name = "debug_stop", Title = "Stop debugging", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Ends the debugging session. A program the debugger started is ended with it, and what it held in memory is lost, so ask before stopping a session you did not start. From a process the user attached to, the debugger detaches, and the process keeps running. Breakpoints stay set. Use it when you are done with a program you started with debug_start.")]
    public async Task<Done> Stop(CancellationToken cancellationToken) =>
        new(await host.StopAsync(cancellationToken).ConfigureAwait(false) switch
        {
            DebugStopOutcome.Ended => "The debugging session is ended, with the program it started.",
            DebugStopOutcome.Detached => "The debugger detached from the process, which keeps running.",
            _ => "Nothing was being debugged.",
        });

    [McpServerTool(Name = "debug_evaluate", Title = "Evaluate an expression where the program stopped", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Evaluates a C# expression in a frame of the stopped program and returns its value and type: a variable, a member access, an indexer, a method call. The expression runs in the program being debugged, so a call or an assignment has its side effects there. A value with a reference has members: debug_variables reads them. Use it to check an assumption at a breakpoint.")]
    public async Task<DebugValue> Evaluate(
        [Description("A C# expression, in terms of what is in scope in that frame: order.Lines.Count, items[0].Name, this.Total.")] string expression,
        [Description("The frame to evaluate in: an index from debug_state's frames, 0 for where the program stopped.")] int frame = 0,
        CancellationToken cancellationToken = default)
    {
        expression = (expression ?? "").Trim();
        if (expression.Length == 0) throw new McpException("Give an expression to evaluate.");
        if (frame < 0) throw new McpException("frame is an index from debug_state's frames, starting at 0.");
        var value = await host.EvaluateAsync(expression, frame, cancellationToken).ConfigureAwait(false);
        return new(expression, ToolInput.Clip(value.Value, 4000) ?? "", Empty(value.Type), value.Reference > 0 ? value.Reference : null);
    }

    private static void Wait(int waitMs)
    {
        if (waitMs is < 0 or > 60000) throw new McpException("waitMs must be between 0 and 60000.");
    }

    private async Task<DebugState> AfterAsync(int waitMs, CancellationToken cancellationToken)
    {
        if (waitMs > 0) await host.WaitForStopAsync(TimeSpan.FromMilliseconds(waitMs), cancellationToken).ConfigureAwait(false);
        return State(await host.GetStateAsync(0, 20, 60, cancellationToken).ConfigureAwait(false));
    }

    private DebugState State(StudioDebugState state)
    {
        string? note = state.State switch
        {
            DebugRunState.NotRunning => "No program is being debugged. " + (options.Allows(McpAccess.Launch)
                ? "debug_start builds and starts the startup project under the debugger."
                : "The user starts one with F5; you could with debug_start once they allow starting programs under Settings > Agents."),
            DebugRunState.Running => "The program is running. debug_state says when it has stopped; debug_pause stops it where it is.",
            _ when state.Frames is not { Count: > 0 } => "The debugger gave no call stack for this stop.",
            _ => null,
        };
        if (state.State != DebugRunState.Stopped) return new(state.State, state.Status, Error: Empty(state.Error), Note: note);
        return new(state.State, state.Status, Empty(state.Reason), ToolInput.Clip(Empty(state.Exception), 4000), state.ThreadId, Empty(state.ThreadName),
            [.. (state.Frames ?? []).Select(f => new DebugFrameRow(f.Index, ToolInput.Clip(f.Name, 300) ?? "", Empty(f.Path), f.Line > 0 ? f.Line : null))], state.FrameIndex,
            [.. (state.Locals ?? []).Select(Variable)], state.LocalsTruncated ? true : null, Empty(state.Error), note);
    }

    private static DebugVariableRow Variable(StudioVariable variable) => new(variable.Name, ToolInput.Clip(variable.Value, MostValue) ?? "", Empty(variable.Type), variable.Reference > 0 ? variable.Reference : null);

    private static BreakpointRow Breakpoint(StudioBreakpoint b) => new(b.Path, b.Line, b.Enabled, b.Status, Empty(b.Condition), Empty(b.HitCount), Empty(b.LogMessage),
        b.BoundLine is { } bound && bound != b.Line ? bound : null, b.Hits > 0 ? b.Hits : null);

    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
