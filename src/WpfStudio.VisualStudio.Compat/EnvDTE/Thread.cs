namespace EnvDTE;

/// <summary>
/// A thread of a program.
/// </summary>
public interface Thread
{
    DTE DTE { get; }

    Debugger Parent { get; }

    Threads Collection { get; }

    int ID { get; }

    string Name { get; }

    bool IsAlive { get; }

    Program Program { get; }

    StackFrames StackFrames { get; }
}
