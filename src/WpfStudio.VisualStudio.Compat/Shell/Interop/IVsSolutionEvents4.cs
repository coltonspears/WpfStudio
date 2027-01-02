namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about changes to projects.
/// </summary>
public interface IVsSolutionEvents4
{
    int OnAfterRenameProject(IVsHierarchy pHierarchy);

    int OnQueryChangeProjectParent(IVsHierarchy pHierarchy, IVsHierarchy pNewParentHier, ref int pfCancel);

    int OnAfterChangeProjectParent(IVsHierarchy pHierarchy);

    int OnAfterAsynchOpenProject(IVsHierarchy pHierarchy, int fAdded);
}
