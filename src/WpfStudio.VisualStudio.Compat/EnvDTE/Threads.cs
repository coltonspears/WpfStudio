using System.Collections;

namespace EnvDTE;

/// <summary>
/// The threads of a program.
/// </summary>
public interface Threads : IEnumerable
{
    DTE DTE { get; }

    Debugger Parent { get; }

    int Count { get; }

    Thread Item(object index);

    new IEnumerator GetEnumerator();
}
