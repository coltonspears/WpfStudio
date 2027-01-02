using EnvDTE80;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of projects that come and go.
/// </summary>
internal sealed class ProjectHappenings : ProjectsEvents
{
    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="automation">The model.</param>
    public ProjectHappenings(IAutomation automation)
    {
        var solution = new SolutionHappenings(automation);
        solution.ProjectAdded += project => ItemAdded?.Invoke(project);
        solution.ProjectRemoved += project => ItemRemoved?.Invoke(project);
    }

    /// <inheritdoc/>
    public event _dispProjectsEvents_ItemAddedEventHandler? ItemAdded;

    /// <inheritdoc/>
    public event _dispProjectsEvents_ItemRemovedEventHandler? ItemRemoved;

    /// <inheritdoc/>
    public event _dispProjectsEvents_ItemRenamedEventHandler? ItemRenamed
    {
        add { }
        remove { }
    }
}
