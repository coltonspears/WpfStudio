using EnvDTE;
using Thread = EnvDTE.Thread;

namespace EnvDTE90a;

/// <summary>
/// A call of a thread, with its place in the source.
/// </summary>
public interface StackFrame2 : StackFrame
{
    new DTE DTE { get; }

    new Thread Parent { get; }

    new StackFrames Collection { get; }

    new string FunctionName { get; }

    new string Language { get; }

    new string Module { get; }

    new string ReturnType { get; }

    new Expressions Arguments { get; }

    new Expressions Locals { get; }

    uint Depth { get; }

    bool UserCode { get; }

    string FileName { get; }

    uint LineNumber { get; }
}
