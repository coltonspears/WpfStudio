namespace EnvDTE;

/// <summary>
/// Tells about files of projects.
/// </summary>
public interface _dispProjectItemsEvents_Event
{
    event _dispProjectItemsEvents_ItemAddedEventHandler ItemAdded;

    event _dispProjectItemsEvents_ItemRemovedEventHandler ItemRemoved;

    event _dispProjectItemsEvents_ItemRenamedEventHandler ItemRenamed;
}
