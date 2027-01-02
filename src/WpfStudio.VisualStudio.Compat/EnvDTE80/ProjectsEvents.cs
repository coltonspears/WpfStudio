namespace EnvDTE80;

/// <summary>
/// Tells about projects.
/// </summary>
public interface ProjectsEvents : _dispProjectsEvents_Event
{
    new event _dispProjectsEvents_ItemAddedEventHandler ItemAdded;

    new event _dispProjectsEvents_ItemRemovedEventHandler ItemRemoved;

    new event _dispProjectsEvents_ItemRenamedEventHandler ItemRenamed;

}
