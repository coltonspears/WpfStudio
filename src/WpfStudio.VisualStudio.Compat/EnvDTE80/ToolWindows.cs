using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// The IDE's own windows.
/// </summary>
public interface ToolWindows
{
    DTE DTE { get; }

    ErrorList ErrorList { get; }

    OutputWindow OutputWindow { get; }

    UIHierarchy SolutionExplorer { get; }

    object GetToolWindow(string Name);
}
