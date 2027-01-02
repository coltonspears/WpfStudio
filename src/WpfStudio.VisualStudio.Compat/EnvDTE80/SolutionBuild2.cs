using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// Builds the solution.
/// </summary>
public interface SolutionBuild2 : SolutionBuild
{
    new DTE DTE { get; }

    new Solution Parent { get; }

    new SolutionConfiguration ActiveConfiguration { get; }

    new vsBuildState BuildState { get; }

    new int LastBuildInfo { get; }

    new object StartupProjects { get; set; }

    new void Build(bool WaitForBuildToFinish = false);

    new void Debug();

    new void Clean(bool WaitForCleanToFinish = false);

    new void Run();

    new void BuildProject(string SolutionConfiguration, string ProjectUniqueName, bool WaitForBuildToFinish = false);

    int LastPublishInfo { get; }
}
