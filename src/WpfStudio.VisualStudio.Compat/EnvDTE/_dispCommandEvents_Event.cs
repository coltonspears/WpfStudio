namespace EnvDTE;

/// <summary>
/// Tells about commands.
/// </summary>
public interface _dispCommandEvents_Event
{
    event _dispCommandEvents_BeforeExecuteEventHandler BeforeExecute;

    event _dispCommandEvents_AfterExecuteEventHandler AfterExecute;
}
