using System.Collections;

namespace EnvDTE;

/// <summary>
/// Processes that can be debugged.
/// </summary>
public interface Processes : IEnumerable
{
    DTE DTE { get; }

    Debugger Parent { get; }

    int Count { get; }

    Process Item(object index);

    new IEnumerator GetEnumerator();
}
