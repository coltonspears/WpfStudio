namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about builds of each project.
/// </summary>
public interface IVsUpdateSolutionEvents2 : IVsUpdateSolutionEvents
{
    new int UpdateSolution_Begin(ref int pfCancelUpdate);

    new int UpdateSolution_Done(int fSucceeded, int fModified, int fCancelCommand);

    new int UpdateSolution_StartUpdate(ref int pfCancelUpdate);

    new int UpdateSolution_Cancel();

    new int OnActiveProjectCfgChange(IVsHierarchy pIVsHierarchy);

    int UpdateProjectCfg_Begin(IVsHierarchy pHierProj, IVsCfg pCfgProj, IVsCfg pCfgSln, uint dwAction, ref int pfCancel);

    int UpdateProjectCfg_Done(IVsHierarchy pHierProj, IVsCfg pCfgProj, IVsCfg pCfgSln, uint dwAction, int fSuccess, int fCancel);
}
