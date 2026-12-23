using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.LaunchSets;
using WpfStudio.Contracts;
using WpfStudio.Core.Run.LaunchSets;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Several startup projects: the launch set that Run and Debug start instead of the single startup project, the startup
/// dropdown that offers it, and the hook at the start of Run and Start debugging.
/// </summary>
public sealed partial class ShellViewModel
{
    private LaunchSetsViewModel? _launchSets;
    private ObservableCollection<object>? _startupChoices;
    private readonly StartupSetChoice _chooseSeveralProjects = new("Several projects…", opensEditor: true);
    private StartupSetChoice? _chosenSetChoice;
    private bool _updatingStartupChoices;
    private ILaunchSetPlumbing? _launchSetPlumbing;
    private LaunchSetRunner? _launchSetRunner;

    /// <summary>The workspace's launch sets and their editor. Made when first asked for, by the run toolbar, and not before.</summary>
    public LaunchSetsViewModel LaunchSets => _launchSets ?? CreateLaunchSets();

    /// <summary>What the startup dropdown lists: the projects, then the chosen launch set while there is one, then "Several projects…".</summary>
    public ObservableCollection<object> StartupChoices { get { _ = LaunchSets; return _startupChoices!; } }

    /// <summary>The startup dropdown's selection: the chosen launch set, else the startup project. Choosing a project leaves the set.</summary>
    public object? StartupChoice
    {
        get => _launchSets?.Chosen is not null ? _chosenSetChoice : StartupProject;
        set
        {
            if (_updatingStartupChoices) return;
            switch (value)
            {
                case WorkspaceProject project:
                    if (_launchSets?.Chosen is not null) _launchSets.ChooseAsync(null).Forget(ReportBackgroundFault);
                    StartupProject = project;
                    OnPropertyChanged();
                    break;
                case StartupSetChoice { OpensEditor: true }:
                    // The dropdown goes on showing what Run starts; the editor's item is a command, put back once the selection settles.
                    _dispatcher.Post(() => OnPropertyChanged(nameof(StartupChoice)));
                    ChooseStartupProjectsCommand.Execute(null);
                    break;
                case null when _launchSets?.Chosen is null:
                    StartupProject = null;
                    break;
            }
        }
    }

    /// <summary>The run plumbing launch sets start their projects through; tests replace it with a recording fake.</summary>
    internal ILaunchSetPlumbing LaunchSetPlumbing
    {
        get => _launchSetPlumbing ??= new LaunchSetPlumbing(_build, Debugger);
        set => _launchSetPlumbing = value;
    }

    private LaunchSetRunner LaunchSetRunner => _launchSetRunner ??= new(this, WorkspaceLifecycle, DocumentSessions, BuildAndLaunch, () => LaunchSetPlumbing);

    private LaunchSetsViewModel CreateLaunchSets()
    {
        var launchSets = _launchSets = new(new LaunchSetStore(_paths.DataDirectory), DiscoverFrameworksAsync, status => Status = status);
        _startupChoices = [.. ProjectsByName, _chooseSeveralProjects];
        Projects.CollectionChanged += SyncStartupChoices;
        launchSets.PropertyChanged += LaunchSetsChanged;
        PropertyChanged += WatchForLaunchSets;
        if (Workspace is { } workspace) launchSets.SetWorkspaceAsync(workspace.Path).Forget(ReportBackgroundFault);
        return launchSets;
    }

    /// <summary>The frameworks a project builds for, as the run toolbar finds them for the startup project.</summary>
    private async Task<IReadOnlyList<string>> DiscoverFrameworksAsync(string projectPath, CancellationToken cancellationToken)
    {
        if (!System.IO.File.Exists(projectPath)) return [];
        var configuration = Configuration;
        var targets = await Task.Run(() => _build.DiscoverLaunchTargetsAsync(projectPath, cancellationToken, configuration), cancellationToken);
        return targets.FirstOrDefault()?.TargetFrameworks ?? [];
    }

    private void WatchForLaunchSets(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StartupProject)) { if (_launchSets?.Chosen is null) OnPropertyChanged(nameof(StartupChoice)); }
        else if (e.PropertyName == nameof(Workspace)) LaunchSets.SetWorkspaceAsync(Workspace?.Path).Forget(ReportBackgroundFault);
    }

    private void LaunchSetsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchSetsViewModel.Chosen)) ShowChosenSet();
        // The designer's native preview would cover the editor.
        else if (e.PropertyName == nameof(LaunchSetsViewModel.IsOpen)) { if (LaunchSets.IsOpen) Designer.IsOverlayOpen = true; else UpdateDesignerOverlay(); }
    }

    private void ShowChosenSet()
    {
        var choices = StartupChoices;
        _updatingStartupChoices = true;
        try
        {
            if (_chosenSetChoice is not null) choices.Remove(_chosenSetChoice);
            _chosenSetChoice = LaunchSets.Chosen is { } set ? new StartupSetChoice(set.Name, opensEditor: false) : null;
            if (_chosenSetChoice is not null) choices.Insert(choices.IndexOf(_chooseSeveralProjects), _chosenSetChoice);
        }
        finally { _updatingStartupChoices = false; }
        OnPropertyChanged(nameof(StartupChoice));
    }

    /// <summary>The projects as the dropdowns list them. <see cref="Projects"/> keeps the solution's order, which decides the default startup project.</summary>
    private IEnumerable<WorkspaceProject> ProjectsByName => Projects.OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Follows the project list in place: the projects are the dropdown's first items, by name.</summary>
    private void SyncStartupChoices(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var choices = _startupChoices!;
        _updatingStartupChoices = true;
        try
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add when e.NewItems is not null:
                    foreach (WorkspaceProject project in e.NewItems) InsertByName(choices, project);
                    break;
                case NotifyCollectionChangedAction.Remove when e.OldItems is not null:
                    foreach (var project in e.OldItems) choices.Remove(project!);
                    break;
                case NotifyCollectionChangedAction.Replace when e.NewItems is not null && e.OldItems is not null:
                    foreach (var project in e.OldItems) choices.Remove(project!);
                    foreach (WorkspaceProject project in e.NewItems) InsertByName(choices, project);
                    break;
                case NotifyCollectionChangedAction.Move:
                    break;
                default:
                    choices.Clear();
                    foreach (var project in ProjectsByName) choices.Add(project);
                    if (_chosenSetChoice is not null) choices.Add(_chosenSetChoice);
                    choices.Add(_chooseSeveralProjects);
                    break;
            }
        }
        finally { _updatingStartupChoices = false; }
        OnPropertyChanged(nameof(StartupChoice));
    }

    private static void InsertByName(ObservableCollection<object> choices, WorkspaceProject project)
    {
        var index = 0;
        while (index < choices.Count && choices[index] is WorkspaceProject listed && StringComparer.OrdinalIgnoreCase.Compare(listed.Name, project.Name) <= 0)
            index++;
        choices.Insert(index, project);
    }

    /// <summary>Opens the launch set editor with the solution's runnable projects.</summary>
    [RelayCommand] private Task ChooseStartupProjectsAsync() => GuardAsync(async () =>
    {
        if (Workspace is null) { Status = "Open a solution first, then choose the projects to start"; return; }
        var runnable = Projects.Where(project => project.IsExecutable).ToArray();
        if (runnable.Length == 0) { Status = "This solution has no project that can be started"; return; }
        await LaunchSets.SetWorkspaceAsync(Workspace.Path);
        await LaunchSets.OpenAsync(runnable, StartupProject?.ProjectPath);
    });

    /// <summary>
    /// Run and Start debugging start the chosen launch set, if there is one, instead of the startup project: true when it did.
    /// F5 on a program that is being debugged continues it or says so, as it does without a set.
    /// </summary>
    private async Task<bool> TryRunLaunchSetAsync(bool debug, CancellationToken cancel)
    {
        if (_launchSets?.Chosen is not { } set || Workspace is null || (debug && Debugger.IsActive)) return false;
        await LaunchSetRunner.RunAsync(set, debug, cancel);
        return true;
    }
}
