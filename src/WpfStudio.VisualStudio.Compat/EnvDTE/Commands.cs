using System.Collections;

namespace EnvDTE;

/// <summary>
/// The commands of the IDE.
/// </summary>
public interface Commands : IEnumerable
{
    DTE DTE { get; }

    DTE Parent { get; }

    int Count { get; }

    Command Item(object index, int ID = 0);

    new IEnumerator GetEnumerator();

    void Raise(string Guid, int ID, ref object CustomIn, ref object CustomOut);
}
