namespace EnvDTE80;

/// <summary>
/// Tells about windows that show and hide.
/// </summary>
public interface _dispWindowVisibilityEvents_Event
{
    event _dispWindowVisibilityEvents_WindowHidingEventHandler WindowHiding;

    event _dispWindowVisibilityEvents_WindowShowingEventHandler WindowShowing;
}
