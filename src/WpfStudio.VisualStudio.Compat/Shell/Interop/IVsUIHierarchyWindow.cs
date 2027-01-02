namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The window that shows the hierarchies, such as the Solution Explorer.
/// </summary>
public interface IVsUIHierarchyWindow
{
    int GetItemState(IVsUIHierarchy pHier, uint itemid, uint dwStateMask, out uint pdwState);

    int ExpandItem(IVsUIHierarchy pUIH, uint itemid, EXPANDFLAGS expf);

    int GetCurrentSelection(out IntPtr ppHier, out uint pitemid, out IVsMultiItemSelect ppMIS);
}
