namespace EnvDTE;

/// <summary>
/// Builds the solution.
/// </summary>
public interface SolutionBuild
{
    DTE DTE { get; }

    Solution Parent { get; }

    SolutionConfiguration ActiveConfiguration { get; }

    vsBuildState BuildState { get; }

    int LastBuildInfo { get; }

    object StartupProjects { get; set; }

    void Build(bool WaitForBuildToFinish = false);

    void Debug();

    void Clean(bool WaitForCleanToFinish = false);

    void Run();

    void BuildProject(string SolutionConfiguration, string ProjectUniqueName, bool WaitForBuildToFinish = false);
}
