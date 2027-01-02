using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// The entries of the Error List.
/// </summary>
public interface ErrorItems
{
    DTE DTE { get; }

    ErrorList Parent { get; }

    int Count { get; }

    ErrorItem Item(object index);
}
