using System.Collections;

namespace Microsoft.VisualStudio.CommandBars;

/// <summary>
/// The entries of a menu or toolbar.
/// </summary>
public interface CommandBarControls : IEnumerable
{
    int Count { get; }

    CommandBarControl this[object Index] { get; }

    new IEnumerator GetEnumerator();

    CommandBarControl Add(object Type, object Id, object Parameter, object Before, object Temporary);
}
