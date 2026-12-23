using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// Working on one or a handful of a solution's projects: projects pinned to the top of the tree, the tree focused on
/// some of them, and projects hidden from it. Nothing is unloaded, so builds, search and errors still cover them all.
/// </summary>
public sealed partial class SolutionExplorerViewModel
{
    /// <summary>The projects <see cref="ProjectRows"/> was filled from, to tell a change of the view from a change of the solution.</summary>
    private IReadOnlyList<string> _listedProjects = [];

    /// <summary>The workspace <see cref="ProjectView"/> belongs to. While another one loads this is already the new one, before the shell has moved to it.</summary>
    private string? _projectViewWorkspace;

    /// <summary>Raised when the user changes the view of a workspace, so that the shell can save it for that workspace.</summary>
    internal event Action<string, ProjectView>? ProjectViewChanged;

    /// <summary>What the user pinned, hid and focused on. It can name projects the solution does not have at the moment.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOnlyPinned))]
    [NotifyPropertyChangedFor(nameof(PinLabel))]
    public partial ProjectView ProjectView { get; private set; } = ProjectView.Everything;

    /// <summary>The list that chooses which projects are shown.</summary>
    [ObservableProperty]
    public partial bool IsProjectListOpen { get; set; }

    [ObservableProperty]
    public partial string ProjectListFilter { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoProjectRows))]
    public partial IReadOnlyList<ProjectViewRow> ProjectRows { get; private set; } = [];

    public bool HasNoProjectRows => ProjectRows.Count == 0;

    /// <summary>"3 of 12 projects shown" while some are left out; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProjectViewNarrowed))]
    [NotifyPropertyChangedFor(nameof(NoMatchesText))]
    public partial string ProjectViewSummary { get; private set; } = "";

    public bool IsProjectViewNarrowed => ProjectViewSummary.Length > 0;

    /// <summary>There is more than one project to choose from.</summary>
    [ObservableProperty]
    public partial bool CanChooseShownProjects { get; private set; }

    /// <summary>A project that is in the solution is pinned.</summary>
    [ObservableProperty]
    public partial bool HasPinnedProjects { get; private set; }

    public bool ShowOnlyPinned
    {
        get => EffectiveProjectView is { OnlyPinned: true, Focused.Count: 0 };
        set
        {
            if (value != ShowOnlyPinned)
                ChangeProjectView(ProjectView.ShowOnlyPinned(value));
            OnPropertyChanged();
        }
    }

    public string PinLabel => SelectedNode is { IsProjectNode: true } node && ProjectView.IsPinned(node.Path) ? "Unpin from top" : "Pin to top";
    public string NoMatchesText => IsProjectViewNarrowed ? "No files match the filter in the projects shown" : "No files match the filter";

    /// <summary>Every project the tree could show: the solution's, loaded or not, and loaded ones from outside it.</summary>
    private IReadOnlyList<string> AllProjectPaths =>
        [.. SolutionProjects.Concat(_projects.Select(project => project.ProjectPath)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The view as it applies to the projects there are.</summary>
    private ProjectView EffectiveProjectView => ProjectView.For(AllProjectPaths);

    internal bool IsProjectShown(string path) => EffectiveProjectView.IsShown(path);

    /// <summary>Applies the view saved for the workspace that is about to load; null when there is none.</summary>
    internal void UseProjectView(ProjectView view, string? workspacePath)
    {
        _projectViewWorkspace = workspacePath;
        ProjectView = view;
        RefreshProjectViewState();
    }

    internal void SetProjectPinned(string path, bool pinned) => ChangeProjectView(pinned ? ProjectView.Pin(path) : ProjectView.Unpin(path));

    /// <summary>Shows or hides one project. The last one shown stays, since an empty tree would only look broken.</summary>
    internal void SetProjectShown(string path, bool shown)
    {
        var all = AllProjectPaths;
        var view = EffectiveProjectView;
        if (!shown && all.Count(view.IsShown) <= 1)
        {
            _host.ReportStatus("At least one project stays shown in Solution Explorer");
            return;
        }
        ChangeProjectView(view.Show(path, shown, all));
    }

    /// <summary>Shows only <paramref name="projects"/>.</summary>
    internal void FocusOnProjects(IReadOnlyList<string> projects)
    {
        if (projects.Count == 0)
            return;
        ChangeProjectView(ProjectView.FocusOn(projects));
        _host.ReportStatus($"Solution Explorer shows only {LoadedProjects.Names(projects)}. The other projects are still loaded.");
    }

    private void ChangeProjectView(ProjectView view)
    {
        if (view == ProjectView)
            return;
        ProjectView = view;
        if (_projectViewWorkspace is { } workspace)
            ProjectViewChanged?.Invoke(workspace, view);
        if (_projects.Count > 0 || SolutionProjects.Count > 0)
            Rebuild(keepState: true);
        else
            RefreshProjectViewState();
    }

    /// <summary>Lets the tree show the project at <paramref name="path"/>, whatever left it out.</summary>
    private void EnsureProjectShown(string path)
    {
        if (!IsProjectShown(path))
            SetProjectShown(path, true);
    }

    /// <summary>What the header, the strip above the tree and the list of projects say about the view.</summary>
    private void RefreshProjectViewState()
    {
        var all = AllProjectPaths;
        var view = ProjectView.For(all);
        var shown = all.Count(view.IsShown);
        CanChooseShownProjects = all.Count > 1;
        HasPinnedProjects = all.Any(view.IsPinned);
        ProjectViewSummary = shown < all.Count ? $"{shown} of {all.Count} projects shown" : "";
        OnPropertyChanged(nameof(ShowOnlyPinned));
        OnPropertyChanged(nameof(PinLabel));
        if (!IsProjectListOpen)
            return;
        if (all.SequenceEqual(_listedProjects, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var row in ProjectRows)
                row.Refresh();
        }
        else
        {
            FillProjectRows();
        }
    }

    partial void OnIsProjectListOpenChanged(bool value)
    {
        if (value)
        {
            ProjectListFilter = "";
            FillProjectRows();
        }
        else
        {
            ProjectRows = [];
        }
    }

    partial void OnProjectListFilterChanged(string value) => FillProjectRows();

    /// <summary>Lists the projects by name. A pinned project keeps its place here, so that a row does not jump away as it is pinned.</summary>
    private void FillProjectRows()
    {
        if (!IsProjectListOpen)
            return;
        var names = _projects.GroupBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First().Name, StringComparer.OrdinalIgnoreCase);
        var root = Path.GetDirectoryName(SolutionPath ?? _host.WorkspacePath) ?? "";
        var filter = ProjectListFilter.Trim();
        _listedProjects = AllProjectPaths;
        ProjectRows =
        [
            .. _listedProjects
                .Select(path => new ProjectViewRow(names.GetValueOrDefault(path) ?? Path.GetFileNameWithoutExtension(path), path, RelativeFolder(root, path), names.ContainsKey(path), this))
                .Where(row => row.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || row.Folder.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Folder, StringComparer.OrdinalIgnoreCase)
        ];
    }

    private static string RelativeFolder(string root, string projectPath)
    {
        var folder = Path.GetDirectoryName(projectPath) ?? "";
        if (root.Length == 0)
            return folder;
        var relative = Path.GetRelativePath(root, folder);
        return relative == "." ? "" : relative;
    }

    /// <summary>Pinned projects first, then the others, each by name, as the tree lists them.</summary>
    private static ExplorerNode[] InTreeOrder(IEnumerable<ExplorerNode> projects) =>
    [
        .. projects
            .OrderByDescending(node => node.IsPinned)
            .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(node => node.Path, StringComparer.OrdinalIgnoreCase)
    ];

    // ------------------------------------------------------------------ Commands

    /// <summary>Pins the selected project to the top of the tree, or unpins it.</summary>
    [RelayCommand]
    private void TogglePin()
    {
        if (SelectedNode is not { IsProjectNode: true } node)
        {
            _host.ReportStatus("Select a project in Solution Explorer to pin it");
            return;
        }
        var pinned = !ProjectView.IsPinned(node.Path);
        SetProjectPinned(node.Path, pinned);
        _host.ReportStatus(pinned ? $"Pinned {node.Name} to the top of Solution Explorer" : $"Unpinned {node.Name}");
    }

    /// <summary>Shows only the project of the selected node.</summary>
    [RelayCommand]
    private void FocusOnProject()
    {
        if (SelectedNode?.ProjectPath is { } path)
            FocusOnProjects([path]);
        else
            _host.ReportStatus("Select a project in Solution Explorer to focus on it");
    }

    /// <summary>Shows only the project of the selected node and the projects it references, directly or through others.</summary>
    [RelayCommand]
    private void FocusOnProjectAndReferences()
    {
        if (SelectedNode?.ProjectPath is { } path)
            FocusOnProjects(WithReferences(path));
        else
            _host.ReportStatus("Select a project in Solution Explorer to focus on it");
    }

    private IReadOnlyList<string> WithReferences(string projectPath)
    {
        var graph = new ProjectReferenceGraph(_projects.Select(project => new KeyValuePair<string, IEnumerable<string>>(project.ProjectPath, ReferencedProjects(project))));
        var known = AllProjectPaths.ToDictionary(Path.GetFullPath, path => path, StringComparer.OrdinalIgnoreCase);
        var found = new List<string> { projectPath };
        for (var index = 0; index < found.Count; index++)
        {
            foreach (var reference in graph.ReferencesOf(found[index]))
            {
                if (known.TryGetValue(reference, out var path) && !found.Contains(path, StringComparer.OrdinalIgnoreCase))
                    found.Add(path);
            }
        }
        return found;
    }

    [RelayCommand]
    private void HideProject()
    {
        if (SelectedNode is not { IsProjectNode: true } node)
        {
            _host.ReportStatus("Select a project in Solution Explorer to hide it");
            return;
        }
        var (name, path) = (node.Name, node.Path);
        SetProjectShown(path, false);
        if (!IsProjectShown(path))
            _host.ReportStatus($"Hid {name} from Solution Explorer. It is still loaded and built.");
    }

    /// <summary>Shows every project again. Pinned ones stay at the top.</summary>
    [RelayCommand]
    private void ShowAllProjects()
    {
        if (IsProjectViewNarrowed)
            _host.ReportStatus("Solution Explorer shows every project again");
        ChangeProjectView(ProjectView.ShowAll());
    }

    [RelayCommand]
    private void ToggleOnlyPinned()
    {
        if (!HasPinnedProjects)
        {
            _host.ReportStatus("Pin a project first: right-click it in Solution Explorer and choose Pin to top");
            return;
        }
        ShowOnlyPinned = !ShowOnlyPinned;
        _host.ReportStatus(ShowOnlyPinned ? "Solution Explorer shows only pinned projects" : "Solution Explorer shows every project again");
    }

    [RelayCommand]
    private void CloseProjectList() => IsProjectListOpen = false;
}
