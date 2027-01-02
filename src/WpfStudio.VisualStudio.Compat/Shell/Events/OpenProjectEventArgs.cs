using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// A project has opened.
/// </summary>
public class OpenProjectEventArgs : HierarchyEventArgs
{
    public OpenProjectEventArgs(IVsHierarchy hierarchy, bool isAdded)
        : base(hierarchy)
    {
        IsAdded = isAdded;
    }

    public bool IsAdded { get; }
}
