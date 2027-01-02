namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Builds projects.
/// </summary>
public interface IVsSolutionBuildManager
{
    int StartSimpleUpdateProjectConfiguration(IVsHierarchy pIVsHierarchyToBuild, IVsHierarchy pIVsHierarchyDependent, string pszDependentConfigurationCanonicalName, uint dwFlags, uint dwDefQueryResults, int fSuppressUI);

    int StartSimpleUpdateSolutionConfiguration(uint dwFlags, uint dwDefQueryResults, int fSuppressUI);

    int AdviseUpdateSolutionEvents(IVsUpdateSolutionEvents pIVsUpdateSolutionEvents, out uint pdwCookie);

    int UnadviseUpdateSolutionEvents(uint dwCookie);

    int CanCancelUpdateSolutionConfiguration(out int pfCanCancel);

    int CancelUpdateSolutionConfiguration();

    int QueryBuildManagerBusy(out int pfBuildManagerBusy);

    int get_StartupProject(out IVsHierarchy ppHierarchy);

    int set_StartupProject(IVsHierarchy pHierarchy);

    int DebugLaunch(uint grfLaunch);

    int FindActiveProjectCfg(IntPtr pvReserved1, IntPtr pvReserved2, IVsHierarchy pIVsHierarchy_RequestedProject, IVsProjectCfg[] ppIVsProjectCfg_Active);
}
