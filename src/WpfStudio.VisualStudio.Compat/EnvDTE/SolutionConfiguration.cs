namespace EnvDTE;

/// <summary>
/// A configuration of the solution.
/// </summary>
public interface SolutionConfiguration
{
    DTE DTE { get; }

    string Name { get; }

    void Activate();
}
