using System.Collections;
using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// The commands of the IDE.
/// </summary>
public interface Commands2 : Commands
{
    new DTE DTE { get; }

    new DTE Parent { get; }

    new int Count { get; }

    new Command Item(object index, int ID = 0);

    new IEnumerator GetEnumerator();

    new void Raise(string Guid, int ID, ref object CustomIn, ref object CustomOut);

}
