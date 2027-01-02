namespace EnvDTE;

/// <summary>
/// Hears about commands.
/// </summary>
public delegate void _dispCommandEvents_BeforeExecuteEventHandler(string Guid, int ID, object CustomIn, object CustomOut, ref bool CancelDefault);
