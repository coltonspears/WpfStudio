namespace EnvDTE;

/// <summary>
/// Tells about the debugger.
/// </summary>
public interface _dispDebuggerEvents_Event
{
    event _dispDebuggerEvents_OnEnterRunModeEventHandler OnEnterRunMode;

    event _dispDebuggerEvents_OnEnterDesignModeEventHandler OnEnterDesignMode;

    event _dispDebuggerEvents_OnEnterBreakModeEventHandler OnEnterBreakMode;

    event _dispDebuggerEvents_OnContextChangedEventHandler OnContextChanged;
}
