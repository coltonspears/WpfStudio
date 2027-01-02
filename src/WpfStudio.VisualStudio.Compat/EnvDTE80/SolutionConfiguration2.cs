using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// A configuration of the solution.
/// </summary>
public interface SolutionConfiguration2 : SolutionConfiguration
{
    new DTE DTE { get; }

    new string Name { get; }

    new void Activate();

    string PlatformName { get; }
}
