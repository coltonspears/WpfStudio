using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// Something has happened to a project.
/// </summary>
public class HierarchyEventArgs : EventArgs
{
    public HierarchyEventArgs(IVsHierarchy hierarchy)
    {
        Hierarchy = hierarchy;
    }

    public IVsHierarchy Hierarchy { get; }
}
