namespace EnvDTE;

/// <summary>
/// Hears that the program is paused.
/// </summary>
public delegate void _dispDebuggerEvents_OnEnterBreakModeEventHandler(dbgEventReason Reason, out dbgExecutionAction ExecutionAction);
