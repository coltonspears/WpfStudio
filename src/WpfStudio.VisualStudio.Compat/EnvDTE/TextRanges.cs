using System.Collections;

namespace EnvDTE;

/// <summary>
/// The pieces of text that a search found.
/// </summary>
public interface TextRanges : IEnumerable
{
    DTE DTE { get; }

    int Count { get; }

    new IEnumerator GetEnumerator();
}
