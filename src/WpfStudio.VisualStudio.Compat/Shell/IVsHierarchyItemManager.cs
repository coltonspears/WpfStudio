using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Gives the items of projects as objects.
/// </summary>
public interface IVsHierarchyItemManager
{
    event EventHandler<HierarchyItemEventArgs> AfterInvalidateItems;

    event EventHandler<HierarchyItemEventArgs> OnItemAdded;

    bool IsChangingItems { get; }

    IVsHierarchyItem GetHierarchyItem(IVsHierarchy hierarchy, uint itemId);

    bool TryGetHierarchyItem(IVsHierarchy hierarchy, uint itemId, out IVsHierarchyItem item);

    bool TryGetHierarchyItemIdentity(IVsHierarchy hierarchy, uint itemId, out IVsHierarchyItemIdentity identity);
}
