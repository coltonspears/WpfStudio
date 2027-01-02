using EnvDTE;
using Thread = EnvDTE.Thread;

namespace EnvDTE80;

/// <summary>
/// The debugger.
/// </summary>
public interface Debugger2 : Debugger
{
    new DTE DTE { get; }

    new DTE Parent { get; }

    new dbgDebugMode CurrentMode { get; }

    new Process CurrentProcess { get; set; }

    new Program CurrentProgram { get; set; }

    new Thread CurrentThread { get; set; }

    new StackFrame CurrentStackFrame { get; set; }

    new bool HexDisplayMode { get; set; }

    new bool HexInputMode { get; set; }

    new dbgEventReason LastBreakReason { get; }

    new Breakpoint BreakpointLastHit { get; }

    new Breakpoints AllBreakpointsLastHit { get; }

    new Processes LocalProcesses { get; }

    new Processes DebuggedProcesses { get; }

    new Breakpoints Breakpoints { get; }

    new Expression GetExpression(string ExpressionText, bool UseAutoExpandRules = false, int Timeout = -1);

    new void ExecuteStatement(string Statement, int Timeout = -1, bool TreatAsExpression = false);

    new void RunToCursor(bool WaitForBreakOrEnd = true);

    new void SetNextStatement();

    new void TerminateAll();

    new void Go(bool WaitForBreakOrEnd = true);

    new void Break(bool WaitForBreakMode = true);

    new void Stop(bool WaitForDesignMode = true);

    new void StepInto(bool WaitForBreakOrEnd = true);

    new void StepOver(bool WaitForBreakOrEnd = true);

    new void StepOut(bool WaitForBreakOrEnd = true);

    new void DetachAll();
}
