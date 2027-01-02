using System.Collections;

namespace Microsoft.VisualStudio.CommandBars;

/// <summary>
/// The menus and toolbars of the IDE.
/// </summary>
public interface _CommandBars : IEnumerable
{
    int Count { get; }

    CommandBar ActiveMenuBar { get; }

    CommandBar this[object Index] { get; }

    new IEnumerator GetEnumerator();
}
