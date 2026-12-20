using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>A row of the "Before running, build" setting.</summary>
public sealed record BuildBeforeRunChoice(BuildBeforeRun Value, string Label);

/// <summary>
/// Working on part of a large solution: building the project you are in, a project without the projects it references, what Run
/// and Debug build first, and which of the solution's projects are loaded. The choice of projects is personal state kept per
/// workspace in the profile, like file groups, and never written into the solution unless the user saves it as a filter.
/// </summary>
public sealed partial class ShellViewModel
{
    private WorkspaceStateStore<string>? _projectChoices;
    private ProjectLoadPickerViewModel? _projectPicker;
    private WorkspaceProject? _currentProject;

    /// <summary>The projects chosen to load for each workspace. An empty list leaves it to the workspace file: all of a solution, or what a filter lists.</summary>
    private WorkspaceStateStore<string> ProjectChoices => _projectChoices ??= new("loaded-projects", _paths.DataDirectory);
    /// <summary>The overlay that chooses which of the solution's projects load.</summary>
    public ProjectLoadPickerViewModel ProjectPicker => _projectPicker ??= new(projects => GuardAsync(() => ApplyProjectChoiceAsync(projects)));
    /// <summary>The projects the user chose to load from the open solution, or null when the workspace file decides. Loads, refreshes and a build of the solution use them.</summary>
    public IReadOnlyList<string>? ChosenProjects { get; private set; }

    public static IReadOnlyList<BuildBeforeRunChoice> BuildBeforeRunChoices { get; } =
    [
        new(BuildBeforeRun.StartupProjectAndReferences, "The startup project and what it references"),
        new(BuildBeforeRun.StartupProjectOnly, "Only the startup project"),
        new(BuildBeforeRun.Nothing, "Nothing (run the last build)")
    ];

    /// <summary>What Run without debugging and F5 build before starting the startup project.</summary>
    [ObservableProperty]
    public partial BuildBeforeRun BuildBeforeRun { get; set; }

    partial void OnBuildBeforeRunChanged(BuildBeforeRun value) => ScheduleSettingsSave();

    private void InitializeProjectScope()
    {
        PropertyChanged += ProjectScopeShellChanged;
        Explorer.PropertyChanged += ProjectScopeExplorerChanged;
        Projects.CollectionChanged += (_, _) => RefreshCurrentProject();
        // The picker is an overlay as well, which the designer's native preview must not cover.
        ProjectPicker.PropertyChanged += OverlayFormChanged;
    }

    private void ProjectScopeShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ActiveDocument):
                RefreshCurrentProject();
                break;
            case nameof(StartupProject):
                RefreshCurrentProject();
                BuildStartupProjectCommand.NotifyCanExecuteChanged();
                break;
            case nameof(IsBusy):
                NotifyProjectBuildCommands();
                break;
            case nameof(Workspace):
                if (Workspace is null) ChosenProjects = null;
                Explorer.SolutionProjects = Workspace?.SolutionProjects ?? [];
                Explorer.SolutionPath = Workspace?.SolutionPath;
                OnPropertyChanged(nameof(IsPartiallyLoaded));
                OnPropertyChanged(nameof(CanChooseProjects));
                UnloadProjectCommand.NotifyCanExecuteChanged();
                LoadProjectCommand.NotifyCanExecuteChanged();
                LoadAllProjectsCommand.NotifyCanExecuteChanged();
                ChooseProjectsToLoadCommand.NotifyCanExecuteChanged();
                SaveSolutionFilterCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    private void ProjectScopeExplorerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SolutionExplorerViewModel.SelectedNode)) return;
        RefreshCurrentProject();
        BuildProjectOnlyCommand.NotifyCanExecuteChanged();
        RebuildProjectOnlyCommand.NotifyCanExecuteChanged();
        CleanProjectOnlyCommand.NotifyCanExecuteChanged();
        UnloadProjectCommand.NotifyCanExecuteChanged();
        LoadProjectCommand.NotifyCanExecuteChanged();
    }

    private void NotifyProjectBuildCommands()
    {
        BuildCurrentProjectCommand.NotifyCanExecuteChanged();
        RebuildCurrentProjectCommand.NotifyCanExecuteChanged();
        CleanCurrentProjectCommand.NotifyCanExecuteChanged();
        BuildStartupProjectCommand.NotifyCanExecuteChanged();
        BuildProjectOnlyCommand.NotifyCanExecuteChanged();
        RebuildProjectOnlyCommand.NotifyCanExecuteChanged();
        CleanProjectOnlyCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ The project you are working in

    /// <summary>
    /// The project Build project (Ctrl+B) builds: the one that owns the active editor's file, otherwise the one selected in Solution
    /// Explorer, otherwise the startup project. Null when none of them is a loaded project.
    /// </summary>
    public WorkspaceProject? CurrentProject => _currentProject;
    public string BuildCurrentProjectHeader => ProjectHeader("Build");
    public string RebuildCurrentProjectHeader => ProjectHeader("Rebuild");
    public string CleanCurrentProjectHeader => ProjectHeader("Clean");
    // An underscore in a menu header marks its access key; doubled it shows as itself.
    private string ProjectHeader(string verb) => _currentProject is { } project ? $"{verb} {project.Name.Replace("_", "__", StringComparison.Ordinal)}" : verb + " project";

    public string CurrentProjectToolTip => _currentProject is { } project
        ? $"{project.Name} and the projects it references. This is the project of the file you are editing, otherwise the one selected in Solution Explorer, otherwise the startup project."
        : "Open a file of a project, or select a project in Solution Explorer, to build just that project.";

    public string BuildStartupProjectToolTip => StartupProject is { } startup ? $"{startup.Name} and the projects it references" : "Choose a startup project first";

    private void RefreshCurrentProject()
    {
        var current = ProjectDiscovery.OwningProject(Projects, ActiveDocument?.State.Path)
            ?? (Explorer.SelectedNode?.ProjectPath is { } selected ? Projects.FirstOrDefault(project => project.ProjectPath.Equals(selected, StringComparison.OrdinalIgnoreCase)) : null)
            ?? StartupProject;
        OnPropertyChanged(nameof(BuildStartupProjectToolTip));
        if (ReferenceEquals(current, _currentProject)) return;
        _currentProject = current;
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(BuildCurrentProjectHeader));
        OnPropertyChanged(nameof(RebuildCurrentProjectHeader));
        OnPropertyChanged(nameof(CleanCurrentProjectHeader));
        OnPropertyChanged(nameof(CurrentProjectToolTip));
        BuildCurrentProjectCommand.NotifyCanExecuteChanged();
        RebuildCurrentProjectCommand.NotifyCanExecuteChanged();
        CleanCurrentProjectCommand.NotifyCanExecuteChanged();
    }

    private bool CanBuildCurrentProject() => !IsBusy && _currentProject is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildCurrentProject))]
    private Task BuildCurrentProjectAsync(CancellationToken cancel) => BuildProjectAsync(_currentProject, BuildOperation.Build, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildCurrentProject))]
    private Task RebuildCurrentProjectAsync(CancellationToken cancel) => BuildProjectAsync(_currentProject, BuildOperation.Rebuild, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildCurrentProject))]
    private Task CleanCurrentProjectAsync(CancellationToken cancel) => BuildProjectAsync(_currentProject, BuildOperation.Clean, cancel);

    private bool CanBuildStartupProject() => !IsBusy && StartupProject is not null;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildStartupProject))]
    private Task BuildStartupProjectAsync(CancellationToken cancel) => BuildProjectAsync(StartupProject, BuildOperation.Build, cancel);

    // Project only, from Solution Explorer: the project without the projects it references, which are used as they were last built.
    private bool CanBuildSelectedProjectOnly() => !IsBusy && Explorer.SelectedNode is { IsLoadedProject: true };

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildSelectedProjectOnly))]
    private Task BuildProjectOnlyAsync(CancellationToken cancel) => BuildSelectedProjectOnlyAsync(BuildOperation.Build, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildSelectedProjectOnly))]
    private Task RebuildProjectOnlyAsync(CancellationToken cancel) => BuildSelectedProjectOnlyAsync(BuildOperation.Rebuild, cancel);

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanBuildSelectedProjectOnly))]
    private Task CleanProjectOnlyAsync(CancellationToken cancel) => BuildSelectedProjectOnlyAsync(BuildOperation.Clean, cancel);

    private Task BuildSelectedProjectOnlyAsync(BuildOperation operation, CancellationToken cancel) =>
        Explorer.SelectedNode is { IsLoadedProject: true, ProjectPath: { } path } ? BuildAndLaunch.RunBuildAsync(operation, cancel, path, noDependencies: true) : Task.CompletedTask;

    private Task BuildProjectAsync(WorkspaceProject? project, BuildOperation operation, CancellationToken cancel) =>
        project is null ? Task.CompletedTask : BuildAndLaunch.RunBuildAsync(operation, cancel, project.ProjectPath);

    // ------------------------------------------------------------------ Which projects are loaded

    /// <summary>True when some of the solution's projects are not loaded.</summary>
    public bool IsPartiallyLoaded => Workspace is { } workspace && LoadedProjects.Unloaded(workspace).Count > 0;
    /// <summary>Only a solution, or a filter of one, has projects to choose from.</summary>
    public bool CanChooseProjects => Workspace is { SolutionPath: not null, SolutionProjects.Count: > 0 };

    Task<IReadOnlyList<string>?> IWorkspaceLifecycleHost.ReadProjectChoiceAsync(string workspacePath) => ReadProjectChoiceAsync(workspacePath);

    /// <summary>Reads the projects chosen for a workspace before it loads; null when the workspace file decides.</summary>
    private async Task<IReadOnlyList<string>?> ReadProjectChoiceAsync(string workspacePath)
    {
        var chosen = await ProjectChoices.LoadAsync(workspacePath, _lifetime.Token);
        return ChosenProjects = chosen.Count > 0 ? chosen : null;
    }

    /// <summary>
    /// Loads <paramref name="projects"/> of the solution, with the projects they reference, and keeps the choice for the next time
    /// the workspace opens. All the projects of a solution is no choice at all: the solution file decides again.
    /// </summary>
    private async Task ApplyProjectChoiceAsync(IReadOnlyList<string> projects)
    {
        if (Workspace is not { SolutionPath: not null, SolutionProjects: { } all } workspace) return;
        if (projects.Count == 0)
        {
            Status = "Choose at least one project to load";
            return;
        }
        var everything = !ProjectDiscovery.IsSolutionFilter(workspace.Path) && all.All(path => projects.Contains(path, StringComparer.OrdinalIgnoreCase));
        ChosenProjects = everything ? null : projects;
        await ProjectChoices.SaveAsync(workspace.Path, ChosenProjects ?? [], _lifetime.Token);
        Status = everything ? $"Loading all {all.Count} projects…" : $"Loading {projects.Count} of the {all.Count} projects and what they reference…";
        await ReloadWhenFreeAsync();
    }

    private bool CanChooseProjectsToLoad() => CanChooseProjects;

    [RelayCommand(CanExecute = nameof(CanChooseProjectsToLoad))]
    private Task ChooseProjectsToLoadAsync() => GuardAsync(async () =>
    {
        if (Workspace is not { SolutionPath: { } solution, SolutionProjects: { Count: > 0 } all } workspace)
        {
            Status = "Open a solution to choose which of its projects load";
            return;
        }
        // Cheap XML reads of the project files, no MSBuild: enough to load what a chosen project needs with it.
        var references = await Task.Run(() => ProjectDiscovery.ReadProjectReferences(all, _lifetime.Token), _lifetime.Token);
        if (!ReferenceEquals(Workspace, workspace)) return;
        // The projects chosen before are ticked, so the ones they bring along show as needed rather than chosen.
        ProjectPicker.Open(Path.GetFileNameWithoutExtension(solution), Path.GetDirectoryName(solution)!, all, ChosenProjects ?? LoadedProjects.InSolution(workspace), references, StartupProject?.ProjectPath);
    });

    private bool CanUnloadProject() => CanChooseProjects && Explorer.SelectedNode is { IsLoadedProject: true };

    /// <summary>Unloads the selected project, unless a loaded project references it and so loads it anyway.</summary>
    [RelayCommand(CanExecute = nameof(CanUnloadProject))]
    private Task UnloadProjectAsync() => GuardAsync(async () =>
    {
        if (Explorer.SelectedNode is not { IsLoadedProject: true, ProjectPath: { } path } node || Workspace is not { } workspace) return;
        var loaded = LoadedProjects.InSolution(workspace);
        var rest = loaded.Where(project => !project.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (rest.Length == 0)
        {
            Status = $"{node.Name} is the only loaded project. Load another project before unloading it.";
            return;
        }
        var references = await Task.Run(() => ProjectDiscovery.ReadProjectReferences(rest, _lifetime.Token), _lifetime.Token);
        if (ProjectDiscovery.Dependents(path, rest, references) is { Count: > 0 } dependents)
        {
            Status = $"{node.Name} stays loaded because {LoadedProjects.Names(dependents)} reference{(dependents.Count == 1 ? "s" : "")} it. Unload those first, or choose projects to load.";
            return;
        }
        await ApplyProjectChoiceAsync(rest);
    });

    private bool CanLoadProject() => CanChooseProjects && Explorer.SelectedNode is { IsUnloaded: true };

    [RelayCommand(CanExecute = nameof(CanLoadProject))]
    private Task LoadProjectAsync() => GuardAsync(async () =>
    {
        if (Explorer.SelectedNode is not { IsUnloaded: true, ProjectPath: { } path } || Workspace is not { } workspace) return;
        await ApplyProjectChoiceAsync([.. LoadedProjects.InSolution(workspace), path]);
    });

    private bool CanLoadAllProjects() => IsPartiallyLoaded;

    [RelayCommand(CanExecute = nameof(CanLoadAllProjects))]
    private Task LoadAllProjectsAsync() => GuardAsync(async () =>
    {
        if (Workspace?.SolutionProjects is { Count: > 0 } all) await ApplyProjectChoiceAsync(all);
    });

    // ------------------------------------------------------------------ Edits that projects not loaded could miss

    /// <summary>
    /// What an edit leaves undone because projects of the solution are not loaded: the sentence that names them and what they can use
    /// that the edit renames, removes or changes. Null when the edit changes nothing another project can use, or no unloaded project
    /// references a project it changes. Private and local symbols never need it.
    /// </summary>
    internal async Task<string?> UnloadedProjectsNoteAsync(WorkspaceEditResult result)
    {
        if (result.ApiChanges is not { Count: > 0 } changes || Workspace is not { } workspace || LoadedProjects.Unloaded(workspace) is not { Count: > 0 } unloaded) return null;
        var references = await Task.Run(() => ProjectDiscovery.ReadProjectReferences(unloaded, _lifetime.Token), _lifetime.Token);
        var users = unloaded.Where(project => changes.Any(change => ProjectDiscovery.Dependents(change.ProjectPath, [project], references).Count > 0)).ToArray();
        if (users.Length == 0) return null;
        var symbols = changes.SelectMany(change => change.Symbols).Distinct(StringComparer.Ordinal).ToArray();
        var named = symbols.Length switch { 1 => symbols[0], 2 => $"{symbols[0]} and {symbols[1]}", _ => $"{symbols[0]} and {symbols.Length - 1} more" };
        return $"{LoadedProjects.Names(users)} {(users.Length == 1 ? "is" : "are")} not loaded and can use {named}, which this changes; uses there are not changed.";
    }

    /// <summary>
    /// Asks before an edit that projects not loaded could miss, naming them. Returns the sentence to show with the edit, "" when there
    /// is nothing to ask, or null when the user chose not to go on.
    /// </summary>
    internal async Task<string?> ConfirmUnloadedProjectsAsync(string title, WorkspaceEditResult result)
    {
        if (await UnloadedProjectsNoteAsync(result) is not { } note) return "";
        if (await _dialogs.ConfirmAsync(title, note + Environment.NewLine + Environment.NewLine
            + "Change only the loaded projects? Choose No, then Load all projects, to change every use.")) return note;
        Status = "Not changed: " + note;
        return null;
    }

    private bool CanSaveSolutionFilter() => CanChooseProjects;

    /// <summary>
    /// Writes the loaded projects as a Visual Studio solution filter (.slnf), to share or to open directly. Over a filter of the same
    /// solution it changes only the C# projects loaded or unloaded since, and keeps the rest of its list. The open filter is not the
    /// suggested file, so it is not replaced by accident.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveSolutionFilter))]
    private Task SaveSolutionFilterAsync() => GuardAsync(async () =>
    {
        if (Workspace is not { SolutionPath: { } solution } workspace) return;
        var suggested = Path.ChangeExtension(solution, ".slnf");
        if (string.Equals(Path.GetFullPath(suggested), Path.GetFullPath(workspace.Path), StringComparison.OrdinalIgnoreCase))
            suggested = Path.Combine(Path.GetDirectoryName(solution)!, Path.GetFileNameWithoutExtension(solution) + " (loaded projects).slnf");
        if (await _files.SaveFileAsync("Save as solution filter", "Solution filters|*.slnf", suggested) is not { } target) return;
        var chosen = ChosenProjects;
        var text = await Task.Run(() => ProjectDiscovery.UpdateSolutionFilter(workspace.Path, chosen, target), _lifetime.Token);
        await WpfStudio.Core.IO.AtomicFile.WriteAsync(target, new UTF8Encoding(false).GetBytes(text), _lifetime.Token);
        Status = $"Saved {Path.GetFileName(target)}. Open it here or in Visual Studio to load the same projects.";
    });
}

/// <summary>How many of a solution's projects a snapshot loaded, and which it left out.</summary>
internal static class LoadedProjects
{
    /// <summary>The solution's projects that are loaded, in the solution's order. A referenced project outside the solution is not one of them.</summary>
    public static IReadOnlyList<string> InSolution(WorkspaceSnapshot snapshot)
    {
        var loaded = snapshot.Projects.Select(project => project.ProjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (snapshot.SolutionProjects ?? []).Where(loaded.Contains).ToArray();
    }

    /// <summary>The solution's projects that are not loaded, in the solution's order.</summary>
    public static IReadOnlyList<string> Unloaded(WorkspaceSnapshot snapshot)
    {
        var loaded = snapshot.Projects.Select(project => project.ProjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (snapshot.SolutionProjects ?? []).Where(path => !loaded.Contains(path)).ToArray();
    }

    /// <summary>"12 of 87 projects loaded" when part of the solution is loaded, otherwise "87 projects".</summary>
    public static string Summary(WorkspaceSnapshot snapshot) => snapshot.SolutionProjects is { } all && Unloaded(snapshot).Count > 0
        ? Describe(InSolution(snapshot).Count, all.Count, "loaded")
        : snapshot.Projects.Count == 1 ? "1 project" : $"{snapshot.Projects.Count} projects";

    public static string Describe(int count, int total, string state) => $"{count} of {total} project{(total == 1 ? "" : "s")} {state}";

    /// <summary>Project names for a sentence: "App", "App and Tools", "App, Tools and 3 more".</summary>
    public static string Names(IReadOnlyList<string> paths)
    {
        var names = paths.Select(Path.GetFileNameWithoutExtension).ToArray();
        return names.Length switch
        {
            0 => "",
            1 => names[0]!,
            2 => $"{names[0]} and {names[1]}",
            3 => $"{names[0]}, {names[1]} and {names[2]}",
            _ => $"{names[0]}, {names[1]} and {names.Length - 2} more"
        };
    }
}
