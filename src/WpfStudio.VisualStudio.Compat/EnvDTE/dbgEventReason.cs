namespace EnvDTE;

/// <summary>
/// Why the debugger changed.
/// </summary>
public enum dbgEventReason
{
    dbgEventReasonNone = 1,
    dbgEventReasonGo = 2,
    dbgEventReasonAttachProgram = 3,
    dbgEventReasonDetachProgram = 4,
    dbgEventReasonLaunchProgram = 5,
    dbgEventReasonEndProgram = 6,
    dbgEventReasonStopDebugging = 7,
    dbgEventReasonStep = 8,
    dbgEventReasonBreakpoint = 9,
    dbgEventReasonExceptionThrown = 10,
    dbgEventReasonExceptionNotHandled = 11,
    dbgEventReasonUserBreak = 12,
    dbgEventReasonContextSwitch = 13
}
