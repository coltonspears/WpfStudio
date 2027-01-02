namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// The states of the window that are asked for most, by name.
/// </summary>
public static class KnownUIContexts
{
    public static UIContext NoSolutionContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.NoSolution_guid);

    public static UIContext SolutionExistsContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionExists_guid);

    public static UIContext SolutionOpeningContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionOpening_guid);

    public static UIContext SolutionExistsAndFullyLoadedContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionExistsAndFullyLoaded_guid);

    public static UIContext SolutionExistsAndNotBuildingAndNotDebuggingContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionExistsAndNotBuildingAndNotDebugging_guid);

    public static UIContext SolutionBuildingContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionBuilding_guid);

    public static UIContext SolutionHasSingleProjectContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionHasSingleProject_guid);

    public static UIContext SolutionHasMultipleProjectsContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionHasMultipleProjects_guid);

    public static UIContext NotBuildingAndNotDebuggingContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.NotBuildingAndNotDebugging_guid);

    public static UIContext DebuggingContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.Debugging_guid);

    public static UIContext DesignModeContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.DesignMode_guid);

    public static UIContext CodeWindowContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.CodeWindow_guid);

    public static UIContext ShellInitializedContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.ShellInitialized_guid);

    public static UIContext CSharpProjectContext => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.CSharpProject_guid);

    public static UIContext FolderOpened => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.FolderOpened_guid);

    public static UIContext RepositoryOpen => UIContext.FromUIContextGuid(VSConstants.UICONTEXT.RepositoryOpen_guid);
}
