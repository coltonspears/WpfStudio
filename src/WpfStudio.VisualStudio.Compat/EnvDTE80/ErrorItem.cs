using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// An entry of the Error List.
/// </summary>
public interface ErrorItem
{
    DTE DTE { get; }

    ErrorItems Collection { get; }

    vsBuildErrorLevel ErrorLevel { get; }

    string Description { get; }

    string FileName { get; }

    int Line { get; }

    int Column { get; }

    string Project { get; }

    void Navigate();
}
