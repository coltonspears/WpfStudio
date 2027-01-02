using System.Collections;

namespace EnvDTE;

/// <summary>
/// The windows of the IDE.
/// </summary>
public interface Windows : IEnumerable
{
    DTE Parent { get; }

    int Count { get; }

    DTE DTE { get; }

    Window Item(object index);

    new IEnumerator GetEnumerator();
}
