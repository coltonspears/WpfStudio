namespace EnvDTE;

/// <summary>
/// Hears about builds.
/// </summary>
public delegate void _dispBuildEvents_OnBuildProjConfigDoneEventHandler(string Project, string ProjectConfig, string Platform, string SolutionConfig, bool Success);
