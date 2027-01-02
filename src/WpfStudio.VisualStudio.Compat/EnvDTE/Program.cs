namespace EnvDTE;

/// <summary>
/// A program that is debugged.
/// </summary>
public interface Program
{
    DTE DTE { get; }

    Debugger Parent { get; }

    Programs Collection { get; }

    string Name { get; }

    Process Process { get; }

    Threads Threads { get; }

    bool IsBeingDebugged { get; }
}
