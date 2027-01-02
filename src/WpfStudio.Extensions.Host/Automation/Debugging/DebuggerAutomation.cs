using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;
using Thread = EnvDTE.Thread;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// The debugger in the automation model: what it is doing, the commands that drive it, and what the paused program holds.
/// </summary>
internal sealed class DebuggerAutomation : AutomationObject
{
    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    public DebuggerAutomation(IAutomation automation)
        : base(automation)
    {
        Breakpoints = PartialObject.Of<Breakpoints>(new BreakpointsAutomation(automation));
        LocalProcesses = PartialObject.Of<Processes>(new ProcessesAutomation(automation, System.Diagnostics.Process.GetProcesses));
        DebuggedProcesses = PartialObject.Of<Processes>(new ProcessesAutomation(automation, FindDebugged));
    }

    public DTE Parent => DTE;

    public Breakpoints Breakpoints { get; }

    public Processes LocalProcesses { get; }

    public Processes DebuggedProcesses { get; }

    public Process? CurrentProcess => DebuggedProcesses.Cast<Process>().FirstOrDefault();

    public dbgDebugMode CurrentMode => this switch
    {
        { Debugger.IsActive: false } => dbgDebugMode.dbgDesignMode,
        { Debugger.Pause: not null } => dbgDebugMode.dbgBreakMode,
        _                            => dbgDebugMode.dbgRunMode
    };

    public dbgEventReason LastBreakReason => Reasons.Of(Debugger.Pause);

    public Breakpoint? BreakpointLastHit => Debugger.Pause == PauseReason.Breakpoint && CurrentStackFrame is EnvDTE90a.StackFrame2 frame
        ? Breakpoints.Cast<Breakpoint>().FirstOrDefault(item => item.FileLine == frame.LineNumber && item.File.Equals(frame.FileName, StringComparison.OrdinalIgnoreCase))
        : null;

    public StackFrame? CurrentStackFrame => CurrentThread?.StackFrames is { Count: > 0 } frames ? frames.Item(1) : null;

    public Thread? CurrentThread => Debugger.Thread is { } thread ? PartialObject.Of<Thread>(new ThreadAutomation(Automation, thread)) : null;

    public bool HexDisplayMode => false;

    public bool HexInputMode => false;

    private IIdeDebugger Debugger => Automation.Ide.Debugger;

    public Expression GetExpression(string ExpressionText, bool UseAutoExpandRules = false, int Timeout = -1) =>
        ExpressionAutomation.Create(Automation, ExpressionText, UiWait.For(() => Debugger.EvaluateAsync(ExpressionText)));

    public void ExecuteStatement(string Statement, int Timeout = -1, bool TreatAsExpression = false) => UiWait.For(() => Debugger.EvaluateAsync(Statement));

    public void RunToCursor(bool WaitForBreakOrEnd = true) => Automation.Commands.RunByName("Debug.RunToCursor", argument: null);

    public void Go(bool WaitForBreakOrEnd = true) => Automation.Commands.RunByName("Debug.Start", argument: null);

    public void Break(bool WaitForBreakMode = true) => Automation.Commands.RunByName("Debug.BreakAll", argument: null);

    public void Stop(bool WaitForDesignMode = true) => Automation.Commands.RunByName("Debug.StopDebugging", argument: null);

    public void TerminateAll() => Stop();

    public void DetachAll() => Automation.Commands.RunByName("Debug.DetachAll", argument: null);

    public void StepInto(bool WaitForBreakOrEnd = true) => Automation.Commands.RunByName("Debug.StepInto", argument: null);

    public void StepOver(bool WaitForBreakOrEnd = true) => Automation.Commands.RunByName("Debug.StepOver", argument: null);

    public void StepOut(bool WaitForBreakOrEnd = true) => Automation.Commands.RunByName("Debug.StepOut", argument: null);

    private IEnumerable<System.Diagnostics.Process> FindDebugged()
    {
        if (Debugger.ProcessId is not { } id)
        {
            return [];
        }

        try
        {
            return [System.Diagnostics.Process.GetProcessById(id)];
        }
        catch (ArgumentException)
        {
            // It has just ended, and the debugger doesn't know yet.
            return [];
        }
    }
}
