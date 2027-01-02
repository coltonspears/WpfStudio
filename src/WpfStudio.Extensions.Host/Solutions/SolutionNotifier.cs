using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Tells listeners about solutions and projects that open and close. WpfStudio has closed a solution by the time it is told of, so no listener can stop it.
/// </summary>
internal sealed class SolutionNotifier
{
    private readonly Registrations<IVsSolutionEvents> _listeners = new();

    /// <summary>
    /// Adds a listener.
    /// </summary>
    /// <param name="listener">The listener.</param>
    /// <param name="cookie">The number to remove it by.</param>
    /// <returns>A result of COM.</returns>
    public int Add(IVsSolutionEvents? listener, out uint cookie) => _listeners.Add(listener, out cookie);

    /// <summary>
    /// Removes a listener.
    /// </summary>
    /// <param name="cookie">Its number.</param>
    /// <returns>A result of COM.</returns>
    public int Remove(uint cookie) => _listeners.Remove(cookie);

    /// <summary>
    /// A solution is about to be shown.
    /// </summary>
    /// <param name="path">Its file.</param>
    public void SolutionOpening(string path)
    {
        foreach (var listener in _listeners.Items.OfType<IVsSolutionLoadEvents>())
        {
            listener.OnBeforeOpenSolution(path);
        }
    }

    /// <summary>
    /// A solution is open with all of its projects.
    /// </summary>
    public void SolutionOpened()
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnAfterOpenSolution(pUnkReserved: null, fNewSolution: 0);
            (listener as IVsSolutionLoadEvents)?.OnAfterBackgroundSolutionLoadComplete();
        }
    }

    /// <summary>
    /// A solution closes.
    /// </summary>
    /// <param name="projects">Its projects.</param>
    public void SolutionClosing(IReadOnlyList<ProjectObject> projects)
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnBeforeCloseSolution(pUnkReserved: null);
            foreach (var project in projects)
            {
                listener.OnBeforeCloseProject(project.Interface, fRemoved: 0);
            }
        }
    }

    /// <summary>
    /// A solution is closed.
    /// </summary>
    public void SolutionClosed()
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnAfterCloseSolution(pUnkReserved: null);
        }
    }

    /// <summary>
    /// A folder without a solution is open.
    /// </summary>
    /// <param name="path">The folder.</param>
    public void FolderOpened(string path)
    {
        foreach (var listener in _listeners.Items.OfType<IVsSolutionEvents7>())
        {
            listener.OnAfterOpenFolder(path);
        }
    }

    /// <summary>
    /// A folder is closed.
    /// </summary>
    /// <param name="path">The folder.</param>
    public void FolderClosed(string path)
    {
        foreach (var listener in _listeners.Items.OfType<IVsSolutionEvents7>())
        {
            listener.OnBeforeCloseFolder(path);
            listener.OnAfterCloseFolder(path);
        }
    }

    /// <summary>
    /// A project is open.
    /// </summary>
    /// <param name="project">The project.</param>
    public void ProjectOpened(ProjectObject project)
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnAfterOpenProject(project.Interface, fAdded: 1);
        }
    }

    /// <summary>
    /// A project leaves the solution.
    /// </summary>
    /// <param name="project">The project.</param>
    public void ProjectClosing(ProjectObject project)
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnBeforeCloseProject(project.Interface, fRemoved: 1);
        }
    }
}
