namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Tells which item was added or has to be read again.
/// </summary>
public class HierarchyItemEventArgs(IVsHierarchyItem item) : EventArgs
{
    public IVsHierarchyItem Item { get; } = item;
}
