namespace EnvDTE;

/// <summary>
/// Tells about the solution.
/// </summary>
public interface SolutionEvents : _dispSolutionEvents_Event
{
    new event _dispSolutionEvents_OpenedEventHandler Opened;

    new event _dispSolutionEvents_BeforeClosingEventHandler BeforeClosing;

    new event _dispSolutionEvents_AfterClosingEventHandler AfterClosing;

    new event _dispSolutionEvents_QueryCloseSolutionEventHandler QueryCloseSolution;

    new event _dispSolutionEvents_RenamedEventHandler Renamed;

    new event _dispSolutionEvents_ProjectAddedEventHandler ProjectAdded;

    new event _dispSolutionEvents_ProjectRemovedEventHandler ProjectRemoved;

    new event _dispSolutionEvents_ProjectRenamedEventHandler ProjectRenamed;

}
