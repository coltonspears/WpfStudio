using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// Passes what the solution tells its listeners on as events.
/// </summary>
internal sealed class SolutionListener : IVsSolutionEvents, IVsSolutionLoadEvents, IVsSolutionEvents7
{
    private SolutionListener()
    {
    }

    public event EventHandler<OpenSolutionEventArgs> Opened;

    public event EventHandler<BeforeOpenSolutionEventArgs> Opening;

    public event EventHandler Closing;

    public event EventHandler Closed;

    public event EventHandler Loaded;

    public event EventHandler<OpenProjectEventArgs> ProjectOpened;

    public event EventHandler<CloseProjectEventArgs> ProjectClosing;

    public event EventHandler<FolderEventArgs> FolderOpened;

    public event EventHandler<FolderEventArgs> FolderClosing;

    public event EventHandler<FolderEventArgs> FolderClosed;

    /// <summary>
    /// Begins to listen, for as long as the window is open.
    /// </summary>
    public static SolutionListener Begin()
    {
        var listener = new SolutionListener();
        var solution = (IVsSolution)ServiceProvider.GlobalProvider.GetService(typeof(SVsSolution));
        ErrorHandler.ThrowOnFailure(solution.AdviseSolutionEvents(listener, out _));

        return listener;
    }

    public int OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded)
    {
        ProjectOpened?.Invoke(this, new OpenProjectEventArgs(pHierarchy, fAdded != 0));

        return VSConstants.S_OK;
    }

    public int OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel) => VSConstants.S_OK;

    public int OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved)
    {
        ProjectClosing?.Invoke(this, new CloseProjectEventArgs(pHierarchy, fRemoved != 0));

        return VSConstants.S_OK;
    }

    public int OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy) => VSConstants.S_OK;

    public int OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel) => VSConstants.S_OK;

    public int OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy) => VSConstants.S_OK;

    public int OnAfterOpenSolution(object pUnkReserved, int fNewSolution)
    {
        Opened?.Invoke(this, new OpenSolutionEventArgs(fNewSolution != 0));

        return VSConstants.S_OK;
    }

    public int OnQueryCloseSolution(object pUnkReserved, ref int pfCancel) => VSConstants.S_OK;

    public int OnBeforeCloseSolution(object pUnkReserved)
    {
        Closing?.Invoke(this, EventArgs.Empty);

        return VSConstants.S_OK;
    }

    public int OnAfterCloseSolution(object pUnkReserved)
    {
        Closed?.Invoke(this, EventArgs.Empty);

        return VSConstants.S_OK;
    }

    public int OnBeforeOpenSolution(string pszSolutionFilename)
    {
        Opening?.Invoke(this, new BeforeOpenSolutionEventArgs(pszSolutionFilename));

        return VSConstants.S_OK;
    }

    public int OnBeforeBackgroundSolutionLoadBegins() => VSConstants.S_OK;

    public int OnQueryBackgroundLoadProjectBatch(out bool pfShouldDelayLoadToNextIdle)
    {
        pfShouldDelayLoadToNextIdle = false;

        return VSConstants.S_OK;
    }

    public int OnBeforeLoadProjectBatch(bool fIsBackgroundIdleBatch) => VSConstants.S_OK;

    public int OnAfterLoadProjectBatch(bool fIsBackgroundIdleBatch) => VSConstants.S_OK;

    public int OnAfterBackgroundSolutionLoadComplete()
    {
        Loaded?.Invoke(this, EventArgs.Empty);

        return VSConstants.S_OK;
    }

    public void OnAfterOpenFolder(string folderPath) => FolderOpened?.Invoke(this, new FolderEventArgs(folderPath));

    public void OnBeforeCloseFolder(string folderPath) => FolderClosing?.Invoke(this, new FolderEventArgs(folderPath));

    public void OnQueryCloseFolder(string folderPath, ref int pfCancel)
    {
    }

    public void OnAfterCloseFolder(string folderPath) => FolderClosed?.Invoke(this, new FolderEventArgs(folderPath));

    public void OnAfterLoadAllDeferredProjects()
    {
    }
}
