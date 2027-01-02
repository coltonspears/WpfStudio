namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about builds.
/// </summary>
public interface IVsUpdateSolutionEvents
{
    int UpdateSolution_Begin(ref int pfCancelUpdate);

    int UpdateSolution_Done(int fSucceeded, int fModified, int fCancelCommand);

    int UpdateSolution_StartUpdate(ref int pfCancelUpdate);

    int UpdateSolution_Cancel();

    int OnActiveProjectCfgChange(IVsHierarchy pIVsHierarchy);
}
