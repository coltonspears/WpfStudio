namespace EnvDTE;

/// <summary>
/// The debugger.
/// </summary>
public interface Debugger
{
    DTE DTE { get; }

    DTE Parent { get; }

    dbgDebugMode CurrentMode { get; }

    Process CurrentProcess { get; set; }

    Program CurrentProgram { get; set; }

    Thread CurrentThread { get; set; }

    StackFrame CurrentStackFrame { get; set; }

    bool HexDisplayMode { get; set; }

    bool HexInputMode { get; set; }

    dbgEventReason LastBreakReason { get; }

    Breakpoint BreakpointLastHit { get; }

    Breakpoints AllBreakpointsLastHit { get; }

    Processes LocalProcesses { get; }

    Processes DebuggedProcesses { get; }

    Breakpoints Breakpoints { get; }

    Expression GetExpression(string ExpressionText, bool UseAutoExpandRules = false, int Timeout = -1);

    void ExecuteStatement(string Statement, int Timeout = -1, bool TreatAsExpression = false);

    void RunToCursor(bool WaitForBreakOrEnd = true);

    void SetNextStatement();

    void TerminateAll();

    void Go(bool WaitForBreakOrEnd = true);

    void Break(bool WaitForBreakMode = true);

    void Stop(bool WaitForDesignMode = true);

    void StepInto(bool WaitForBreakOrEnd = true);

    void StepOver(bool WaitForBreakOrEnd = true);

    void StepOut(bool WaitForBreakOrEnd = true);

    void DetachAll();
}
