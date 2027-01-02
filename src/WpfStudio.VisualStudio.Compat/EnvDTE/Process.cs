namespace EnvDTE;

/// <summary>
/// A process that can be debugged.
/// </summary>
public interface Process
{
    DTE DTE { get; }

    Debugger Parent { get; }

    Processes Collection { get; }

    string Name { get; }

    int ProcessID { get; }

    Programs Programs { get; }

    void Attach();

    void Break(bool WaitForBreakMode = true);

    void Detach(bool WaitForBreakOrEnd = true);

    void Terminate(bool WaitForBreakOrEnd = true);
}
