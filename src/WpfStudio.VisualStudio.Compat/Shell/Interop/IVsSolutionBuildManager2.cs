namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// More about builds.
/// </summary>
public interface IVsSolutionBuildManager2 : IVsSolutionBuildManager
{
    new int StartSimpleUpdateProjectConfiguration(IVsHierarchy pIVsHierarchyToBuild, IVsHierarchy pIVsHierarchyDependent, string pszDependentConfigurationCanonicalName, uint dwFlags, uint dwDefQueryResults, int fSuppressUI);

    new int StartSimpleUpdateSolutionConfiguration(uint dwFlags, uint dwDefQueryResults, int fSuppressUI);

    new int AdviseUpdateSolutionEvents(IVsUpdateSolutionEvents pIVsUpdateSolutionEvents, out uint pdwCookie);

    new int UnadviseUpdateSolutionEvents(uint dwCookie);

    new int CanCancelUpdateSolutionConfiguration(out int pfCanCancel);

    new int CancelUpdateSolutionConfiguration();

    new int QueryBuildManagerBusy(out int pfBuildManagerBusy);

    new int get_StartupProject(out IVsHierarchy ppHierarchy);

    new int set_StartupProject(IVsHierarchy pHierarchy);

    new int DebugLaunch(uint grfLaunch);

    int SaveDocumentsBeforeBuild(IVsHierarchy pHier, uint itemid, uint docCookie);
}
