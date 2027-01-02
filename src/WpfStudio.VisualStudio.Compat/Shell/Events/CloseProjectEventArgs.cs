using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// A project is about to close.
/// </summary>
public class CloseProjectEventArgs : HierarchyEventArgs
{
    public CloseProjectEventArgs(IVsHierarchy hierarchy, bool isRemoved)
        : base(hierarchy)
    {
        IsRemoved = isRemoved;
    }

    public bool IsRemoved { get; }
}
