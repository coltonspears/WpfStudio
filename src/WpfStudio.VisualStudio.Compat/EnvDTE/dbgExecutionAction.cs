namespace EnvDTE;

/// <summary>
/// What the debugger does after it has told that the program is paused.
/// </summary>
public enum dbgExecutionAction
{
    dbgExecutionActionDefault = 1,
    dbgExecutionActionGo = 2,
    dbgExecutionActionStopDebugging = 3,
    dbgExecutionActionStepInto = 4,
    dbgExecutionActionStepOut = 5,
    dbgExecutionActionStepOver = 6,
    dbgExecutionActionRunToCursor = 7
}
