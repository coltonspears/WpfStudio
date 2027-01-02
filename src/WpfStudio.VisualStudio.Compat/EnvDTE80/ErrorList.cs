using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// The Error List.
/// </summary>
public interface ErrorList
{
    DTE DTE { get; }

    Window Parent { get; }

    ErrorItems ErrorItems { get; }

    bool ShowErrors { get; set; }

    bool ShowWarnings { get; set; }

    bool ShowMessages { get; set; }
}
