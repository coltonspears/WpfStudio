using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// A process that can be debugged.
/// </summary>
public interface Process2 : Process
{
    new DTE DTE { get; }

    new Debugger Parent { get; }

    new Processes Collection { get; }

    new string Name { get; }

    new int ProcessID { get; }

    new Programs Programs { get; }

    new void Attach();

    new void Break(bool WaitForBreakMode = true);

    new void Detach(bool WaitForBreakOrEnd = true);

    new void Terminate(bool WaitForBreakOrEnd = true);

    bool IsBeingDebugged { get; }

    void Attach2(object Engines);
}
