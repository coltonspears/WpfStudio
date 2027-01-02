using System.Collections;

namespace EnvDTE;

/// <summary>
/// The panes of the Output window.
/// </summary>
public interface OutputWindowPanes : IEnumerable
{
    DTE DTE { get; }

    OutputWindow Parent { get; }

    int Count { get; }

    OutputWindowPane Item(object index);

    new IEnumerator GetEnumerator();

    OutputWindowPane Add(string Name);
}
