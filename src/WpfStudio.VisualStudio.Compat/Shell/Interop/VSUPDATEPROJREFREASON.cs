namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Why a project reference changed.
/// </summary>
public enum VSUPDATEPROJREFREASON
{
    UPR_NoUpdate = 0,
    UPR_ProjectRenamed = 1,
    UPR_ProjectUsedInNewSolution = 2,
    UPR_ItemRenamed = 3,
    UPR_SolutionLocationChanged = 4
}
