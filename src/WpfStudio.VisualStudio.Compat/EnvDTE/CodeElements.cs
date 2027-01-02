using System.Collections;

namespace EnvDTE;

/// <summary>
/// Classes and members.
/// </summary>
public interface CodeElements : IEnumerable
{
    DTE DTE { get; }

    object Parent { get; }

    int Count { get; }

    CodeElement Item(object index);

    new IEnumerator GetEnumerator();
}
