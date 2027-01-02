using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of the solution.
/// </summary>
internal sealed class SolutionHappenings : SolutionEvents, IVsSolutionEvents
{
    private readonly IAutomation _automation;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="automation">The model.</param>
    public SolutionHappenings(IAutomation automation)
    {
        _automation = automation;
        automation.Projects.Notifier.Add(this, out _);
    }

    /// <inheritdoc/>
    public event _dispSolutionEvents_OpenedEventHandler? Opened;

    /// <inheritdoc/>
    public event _dispSolutionEvents_BeforeClosingEventHandler? BeforeClosing;

    /// <inheritdoc/>
    public event _dispSolutionEvents_AfterClosingEventHandler? AfterClosing;

    /// <inheritdoc/>
    public event _dispSolutionEvents_ProjectAddedEventHandler? ProjectAdded;

    /// <inheritdoc/>
    public event _dispSolutionEvents_ProjectRemovedEventHandler? ProjectRemoved;

    /// <inheritdoc/>
    public event _dispSolutionEvents_QueryCloseSolutionEventHandler? QueryCloseSolution
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event _dispSolutionEvents_RenamedEventHandler? Renamed
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event _dispSolutionEvents_ProjectRenamedEventHandler? ProjectRenamed
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public int OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded) => Raise(pHierarchy, project => ProjectAdded?.Invoke(project));

    /// <inheritdoc/>
    public int OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved) => Raise(pHierarchy, project => ProjectRemoved?.Invoke(project));

    /// <inheritdoc/>
    public int OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnAfterOpenSolution(object? pUnkReserved, int fNewSolution)
    {
        Opened?.Invoke();

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int OnQueryCloseSolution(object? pUnkReserved, ref int pfCancel) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int OnBeforeCloseSolution(object? pUnkReserved)
    {
        BeforeClosing?.Invoke();

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int OnAfterCloseSolution(object? pUnkReserved)
    {
        AfterClosing?.Invoke();

        return VSConstants.S_OK;
    }

    private int Raise(IVsHierarchy hierarchy, Action<Project> raise)
    {
        if (_automation.Projects.Find(hierarchy) is { } project)
        {
            raise(_automation.Of(project));
        }

        return VSConstants.S_OK;
    }
}
