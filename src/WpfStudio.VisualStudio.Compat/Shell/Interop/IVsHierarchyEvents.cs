namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Hears about the items of a hierarchy.
/// </summary>
public interface IVsHierarchyEvents
{
    int OnItemAdded(uint itemidParent, uint itemidSiblingPrev, uint itemidAdded);

    int OnItemsAppended(uint itemidParent);

    int OnItemDeleted(uint itemid);

    int OnPropertyChanged(uint itemid, int propid, uint flags);

    int OnInvalidateItems(uint itemidParent);

    int OnInvalidateIcon(IntPtr hicon);
}
