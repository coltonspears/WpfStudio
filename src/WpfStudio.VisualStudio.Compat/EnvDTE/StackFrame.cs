namespace EnvDTE;

/// <summary>
/// A call of a thread.
/// </summary>
public interface StackFrame
{
    DTE DTE { get; }

    Thread Parent { get; }

    StackFrames Collection { get; }

    string FunctionName { get; }

    string Language { get; }

    string Module { get; }

    string ReturnType { get; }

    Expressions Arguments { get; }

    Expressions Locals { get; }
}
