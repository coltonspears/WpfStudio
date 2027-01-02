namespace Microsoft.VisualStudio.Shell.Events;

/// <summary>
/// News of the solution without registering a listener by hand.
/// </summary>
public class SolutionEvents
{
    private static readonly Lazy<SolutionListener> s_listener = new(SolutionListener.Begin);

    private SolutionEvents()
    {
    }

    public static event EventHandler<OpenSolutionEventArgs> OnAfterOpenSolution
    {
        add => s_listener.Value.Opened += value;
        remove => s_listener.Value.Opened -= value;
    }

    public static event EventHandler<BeforeOpenSolutionEventArgs> OnBeforeOpenSolution
    {
        add => s_listener.Value.Opening += value;
        remove => s_listener.Value.Opening -= value;
    }

    public static event EventHandler OnBeforeCloseSolution
    {
        add => s_listener.Value.Closing += value;
        remove => s_listener.Value.Closing -= value;
    }

    public static event EventHandler OnAfterCloseSolution
    {
        add => s_listener.Value.Closed += value;
        remove => s_listener.Value.Closed -= value;
    }

    public static event EventHandler OnAfterBackgroundSolutionLoadComplete
    {
        add => s_listener.Value.Loaded += value;
        remove => s_listener.Value.Loaded -= value;
    }

    public static event EventHandler<OpenProjectEventArgs> OnAfterOpenProject
    {
        add => s_listener.Value.ProjectOpened += value;
        remove => s_listener.Value.ProjectOpened -= value;
    }

    public static event EventHandler<CloseProjectEventArgs> OnBeforeCloseProject
    {
        add => s_listener.Value.ProjectClosing += value;
        remove => s_listener.Value.ProjectClosing -= value;
    }

    public static event EventHandler<FolderEventArgs> OnAfterOpenFolder
    {
        add => s_listener.Value.FolderOpened += value;
        remove => s_listener.Value.FolderOpened -= value;
    }

    public static event EventHandler<FolderEventArgs> OnBeforeCloseFolder
    {
        add => s_listener.Value.FolderClosing += value;
        remove => s_listener.Value.FolderClosing -= value;
    }

    public static event EventHandler<FolderEventArgs> OnAfterCloseFolder
    {
        add => s_listener.Value.FolderClosed += value;
        remove => s_listener.Value.FolderClosed -= value;
    }
}
