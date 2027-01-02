using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Ide.Debugging;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The debugger of the window, for extensions.
/// </summary>
/// <param name="shell">The window.</param>
public sealed class IdeDebugger(ShellViewModel shell) : IIdeDebugger
{
    private const int MaxFrames = 200;
    private const int MaxValues = 500;

    /// <inheritdoc/>
    public bool IsActive => Debugger.IsActive;

    /// <inheritdoc/>
    public int? ProcessId => Debugger.IsActive ? Debugger.DebuggedProcessId : null;

    /// <inheritdoc/>
    public PauseReason? Pause => PauseOf(Debugger);

    /// <inheritdoc/>
    public IReadOnlyList<IdeBreakpoint> Breakpoints => [.. Debugger.Breakpoints.Select(Describe)];

    /// <inheritdoc/>
    public IdeThread? Thread => Debugger.SelectedThread is { } thread ? new IdeThread(thread.Id, thread.Name) : null;

    private DebuggerViewModel Debugger => shell.Debugger;

    /// <summary>
    /// Why a debugger is paused, or null when it isn't.
    /// </summary>
    /// <param name="debugger">The debugger.</param>
    public static PauseReason? PauseOf(DebuggerViewModel debugger) => !debugger.IsStopped
        ? null
        : debugger.StopReason switch
        {
            "step" or "entry" => PauseReason.Step,
            "pause"           => PauseReason.User,
            "exception"       => PauseReason.Exception,
            _                 => PauseReason.Breakpoint
        };

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IdeFrame>> ReadStackAsync() => Debugger.IsStopped
        ? [.. (await Debugger.ReadStoppedStateAsync(0, MaxFrames, 0)).Frames.Select(frame => new IdeFrame(frame.Name, frame.Path, frame.Line))]
        : [];

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IdeValue>> ReadLocalsAsync(int frame) => Debugger.IsStopped
        ? [.. (await Debugger.ReadStoppedStateAsync(frame, frame + 1, MaxValues)).Locals.Select(Describe)]
        : [];

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IdeValue>> ReadMembersAsync(int reference) => Debugger.IsStopped && reference > 0
        ? [.. (await Debugger.ReadVariablesAsync(reference, 0, MaxValues)).Select(Describe)]
        : [];

    /// <inheritdoc/>
    public async Task<IdeValue?> EvaluateAsync(string expression) => await Debugger.EvaluateDataTipValueAsync(expression) is { } value
        ? new IdeValue(expression, value.Value, value.Type ?? "", value.Reference)
        : null;

    /// <inheritdoc/>
    public async Task SetAsync(IdeBreakpoint breakpoint)
    {
        if (Find(breakpoint) is null)
        {
            await Debugger.ToggleBreakpointAsync(breakpoint.Path, breakpoint.Line);
        }

        if (Find(breakpoint) is not { } set)
        {
            throw new InvalidOperationException($"The breakpoint could not be set. {Debugger.Error}");
        }

        set.Enabled = breakpoint.IsEnabled;
        set.Condition = breakpoint.Condition;
        set.HitCondition = breakpoint.HitRule;
        await Debugger.ApplyBreakpointsCommand.ExecuteAsync(null);
    }

    /// <inheritdoc/>
    public Task RemoveAsync(IdeBreakpoint breakpoint) => Find(breakpoint) is { } set ? Debugger.ToggleBreakpointAsync(set.Path, set.Line) : Task.CompletedTask;

    /// <inheritdoc/>
    public Task AttachAsync(int process) => Debugger.AttachToAsync(process);

    private static IdeValue Describe(DapVariable variable) => new(variable.Name, variable.Value, variable.Type, variable.VariablesReference);

    private static IdeBreakpoint Describe(BreakpointViewModel breakpoint) => new(breakpoint.Path, breakpoint.Line)
    {
        IsEnabled = breakpoint.Enabled,
        Condition = breakpoint.Condition,
        HitRule = breakpoint.HitCondition,
        Hits = breakpoint.HitCount,
        IsBound = breakpoint.BoundLine is not null
    };

    private BreakpointViewModel? Find(IdeBreakpoint breakpoint) => Debugger.Breakpoints
        .FirstOrDefault(item => item.Line == breakpoint.Line && item.Path.Equals(System.IO.Path.GetFullPath(breakpoint.Path), StringComparison.OrdinalIgnoreCase));
}
