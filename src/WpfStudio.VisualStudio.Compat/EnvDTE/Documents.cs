using System.Collections;

namespace EnvDTE;

/// <summary>
/// The open documents.
/// </summary>
public interface Documents : IEnumerable
{
    DTE DTE { get; }

    DTE Parent { get; }

    int Count { get; }

    Document Item(object index);

    new IEnumerator GetEnumerator();

    void CloseAll(vsSaveChanges Save = vsSaveChanges.vsSaveChangesPrompt);

    void SaveAll();
}
