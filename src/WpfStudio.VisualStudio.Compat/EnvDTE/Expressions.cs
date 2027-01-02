using System.Collections;

namespace EnvDTE;

/// <summary>
/// Values of a program that is paused.
/// </summary>
public interface Expressions : IEnumerable
{
    DTE DTE { get; }

    Debugger Parent { get; }

    int Count { get; }

    Expression Item(object index);

    new IEnumerator GetEnumerator();
}
