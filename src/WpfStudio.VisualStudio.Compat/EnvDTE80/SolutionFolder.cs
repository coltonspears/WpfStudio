using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// A folder in the solution.
/// </summary>
public interface SolutionFolder
{
    DTE DTE { get; }

    Project Parent { get; }

    bool Hidden { get; set; }

    Project AddFromFile(string FileName);

    Project AddSolutionFolder(string Name);
}
