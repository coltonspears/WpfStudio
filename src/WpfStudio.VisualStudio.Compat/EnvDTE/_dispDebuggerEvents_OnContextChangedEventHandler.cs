namespace EnvDTE;

/// <summary>
/// Hears about the debugger.
/// </summary>
public delegate void _dispDebuggerEvents_OnContextChangedEventHandler(Process NewProcess, object NewProgram, object NewThread, object NewStackFrame);
