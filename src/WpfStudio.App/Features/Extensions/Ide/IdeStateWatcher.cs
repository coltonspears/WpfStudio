using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// Tells extensions when the window does something else.
/// </summary>
public sealed class IdeStateWatcher
{
    private static readonly HashSet<string?> Watched =
        [nameof(ShellViewModel.Workspace), nameof(ShellViewModel.TaskbarState), nameof(ShellViewModel.ActiveDocument)];

    private readonly ShellViewModel _shell;
    private readonly IMessenger _messenger;
    private IdeState _last = new();

    /// <summary>
    /// Creates the watcher.
    /// </summary>
    /// <param name="shell">The window.</param>
    /// <param name="messenger">Passes the news on.</param>
    public IdeStateWatcher(ShellViewModel shell, IMessenger messenger)
    {
        _shell = shell;
        _messenger = messenger;
    }

    /// <summary>
    /// Begins to watch, and tells at once what the window does now.
    /// </summary>
    public void Start()
    {
        _shell.PropertyChanged += OnShellChanged;
        _shell.Debugger.PropertyChanged += OnPartChanged;
        _shell.Explorer.PropertyChanged += OnPartChanged;
        _shell.Features.Git.PropertyChanged += OnPartChanged;
        _shell.BranchStatus.PropertyChanged += OnPartChanged;
        Send();
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Watched.Contains(e.PropertyName))
        {
            Send();
        }
    }

    private void OnPartChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(_shell.Debugger.IsActive) or nameof(_shell.Debugger.IsStopped) or nameof(_shell.Explorer.SelectedNode)
            or nameof(_shell.Features.Git.RepositoryRoot))
        {
            Send();
        }
    }

    private void Send()
    {
        var workspace = _shell.Workspace;
        var projects = workspace?.Projects.Select(project => project.ProjectPath).ToList() ?? [];
        var state = new IdeState
        {
            Solution = workspace?.SolutionPath ?? workspace?.Path,
            // The status bar knows the repository at once, and the Git pane one that was made since.
            Repository = _shell.BranchStatus.RepositoryRoot ?? _shell.Features.Git.RepositoryRoot,
            // The same list again where nothing changed, because states are compared by what they hold.
            Projects = projects.SequenceEqual(_last.Projects) ? _last.Projects : projects,
            IsBuilding = _shell.TaskbarState == TaskbarState.Working,
            IsDebugging = _shell.Debugger.IsActive,
            Pause = IdeDebugger.PauseOf(_shell.Debugger),
            ActiveFile = _shell.ActiveDocument?.State.Path,
            SelectedPath = _shell.Explorer.SelectedNode?.Path
        };
        if (state != _last)
        {
            _last = state;
            _messenger.Send(new IdeStateChangedMessage(state));
        }
    }
}
