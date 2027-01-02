using System.Collections;

namespace EnvDTE;

/// <summary>
/// The programs of a process.
/// </summary>
public interface Programs : IEnumerable
{
    DTE DTE { get; }

    Debugger Parent { get; }

    int Count { get; }

    Program Item(object index);

    new IEnumerator GetEnumerator();
}
