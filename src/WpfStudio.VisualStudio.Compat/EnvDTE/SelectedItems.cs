using System.Collections;

namespace EnvDTE;

/// <summary>
/// What is selected in the Solution Explorer.
/// </summary>
public interface SelectedItems : IEnumerable
{
    int Count { get; }

    DTE DTE { get; }

    DTE Parent { get; }

    bool MultiSelect { get; }

    SelectedItem Item(object index);

    new IEnumerator GetEnumerator();
}
