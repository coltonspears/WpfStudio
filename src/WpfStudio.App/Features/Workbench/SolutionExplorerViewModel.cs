using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Extensions.Explorer;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.App.Features.Workbench;

/// <summary>What the explorer's context commands need beyond <see cref="IWorkbenchHost"/>.</summary>
public interface ISolutionExplorerHost : IWorkbenchHost
{
    string? StartupProjectPath { get; }
    void SetStartupProject(WorkspaceProject project);
}

/// <summary>
/// The Solution Explorer tree: projects under their solution and its solution folders, a name filter that expands every
/// match, and the choice to nest code-behind and partial files under their main file.
/// </summary>
public sealed partial class SolutionExplorerViewModel : ObservableObject
{
    private readonly ISolutionExplorerHost _host;
    private readonly IDesktopService _desktop;
    private readonly IClipboardService _clipboard;
    private readonly ObservableCollection<WorkspaceProject> _projects;
    private (HashSet<string> Expanded, HashSet<string> ClosedFolders, string? Selected)? _stateBeforeFilter;

    /// <param name="projects">The loaded projects, owned by the shell; the tree is rebuilt from them on request.</param>
    public SolutionExplorerViewModel(ISolutionExplorerHost host, ObservableCollection<WorkspaceProject> projects, IDesktopService desktop, IClipboardService clipboard)
    {
        _host = host; _projects = projects; _desktop = desktop; _clipboard = clipboard;
        Nodes.CollectionChanged += (_, _) => NotifyPlaceholders();
    }

    public ObservableCollection<ExplorerNode> Nodes { get; } = [];

    /// <summary>
    /// The templates of extensions for new items and new projects.
    /// </summary>
    public OfferedTemplateChoices OfferedTemplates { get; } = new();

    /// <summary>
    /// The rows that extensions add to the tree. Null while none run.
    /// </summary>
    [ObservableProperty]
    public partial IAddedEntries? Added { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EditFileLabel), nameof(PinLabel))] public partial ExplorerNode? SelectedNode { get; set; }
    /// <summary>Shows only files whose name contains this text, with their folders expanded.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFiltered))] public partial string Filter { get; set; } = "";
    /// <summary>
    /// Whether related files are nested at all: the yes-or-no that settings.json keeps and the toolbar button shows.
    /// Turning it on brings back the way of nesting chosen last.
    /// </summary>
    public bool NestRelatedFiles
    {
        get => NestingMode != FileNestingMode.Off;
        set { if (value != NestRelatedFiles) NestingMode = value ? _lastNesting : FileNestingMode.Off; }
    }
    /// <summary>All the projects of the open solution, loaded or not, in its order. Those not loaded are shown greyed so they can be loaded again.</summary>
    public IReadOnlyList<string> SolutionProjects { get; set; } = [];
    /// <summary>The solution folder of each project of the solution that is in one, by project path, such as <c>src/Tools</c>.</summary>
    public IReadOnlyDictionary<string, string>? SolutionFolders { get; set; }
    /// <summary>The solution the workspace file names: itself, or the solution a solution filter points at. It names the solution node.</summary>
    public string? SolutionPath { get; set; }
    public bool IsFiltered => Filter.Trim().Length > 0;
    /// <summary>The "No workspace open" prompt; a filter with no matches shows its own message instead.</summary>
    public bool ShowPlaceholder => Nodes.Count == 0 && !IsFiltered;
    public bool ShowNoMatches => Nodes.Count == 0 && IsFiltered;
    private void NotifyPlaceholders() { OnPropertyChanged(nameof(ShowPlaceholder)); OnPropertyChanged(nameof(ShowNoMatches)); }

    partial void OnFilterChanged(string value)
    {
        var filtering = value.Trim().Length > 0;
        if (filtering && _stateBeforeFilter == null) _stateBeforeFilter = ExplorerNode.CaptureState(Nodes);
        NotifyPlaceholders();
        if (_host.WorkspacePath == null) return;
        if (filtering)
        {
            var search = Added?.SearchAsync(value.Trim());
            Rebuild(keepState: false);
            ShowFoundAsync(search).Forget(error => _host.ReportStatus(error.Message));
            return;
        }

        Added?.EndSearch();
        var state = _stateBeforeFilter; _stateBeforeFilter = null;
        Rebuild(keepState: false);
        if (state is { } previous) ExplorerNode.RestoreState(Nodes, previous);
    }
    // What extensions find comes later than the files of projects, and can be where the tree has no node yet.
    private async Task ShowFoundAsync(Task<bool>? search)
    {
        if (search is null || !await search)
        {
            return;
        }

        var selected = SelectedNode?.Key;
        Rebuild(keepState: false);
        if (ShownRows(Nodes).FirstOrDefault(node => node.Key == selected) is { } again)
        {
            again.IsSelected = true;
        }
    }

    [RelayCommand] private void ClearFilter() => Filter = "";
    [RelayCommand] private void ToggleNesting()
    {
        NestRelatedFiles = !NestRelatedFiles;
        _host.ReportStatus(NestRelatedFiles ? "Related files nested in Solution Explorer" : "Related files listed separately in Solution Explorer");
    }

    // ------------------------------------------------------------------ Context menu
    [RelayCommand] private Task RevealSelectedAsync() => _host.GuardAsync(() => { if (SelectedNode is { Path.Length: > 0 } node) _desktop.Reveal(node.Path); return Task.CompletedTask; });
    [RelayCommand]
    private void CopySelectedPath()
    {
        var paths = SelectedPaths();
        CopyLines(paths, paths.Count == 1 ? null : $"{paths.Count} paths");
    }

    /// <summary>What <see cref="EditProjectCommand"/> opens for the selected node.</summary>
    public string EditFileLabel => SelectedNode?.Kind == ExplorerNodeKind.Solution ? "Edit solution file" : "Edit project file";
    /// <summary>Opens the solution file on the solution's own node, else the selected node's project file, or the startup project's when nothing is selected.</summary>
    [RelayCommand] private Task EditProjectAsync() => _host.GuardAsync(async () =>
    {
        var path = SelectedNode is { Kind: ExplorerNodeKind.Solution, Path.Length: > 0 } solution ? solution.Path : SelectedNode?.ProjectPath ?? _host.StartupProjectPath;
        if (path != null) await _host.OpenDocumentAsync(path);
    });
    [RelayCommand] private void SetStartupProject()
    {
        if (_projects.FirstOrDefault(p => p.ProjectPath == SelectedNode?.ProjectPath) is { } project) _host.SetStartupProject(project);
    }

    /// <summary>Lists loose files from a folder, as shown while the project model is still loading or when it has no projects.</summary>
    public void ShowFiles(string root, IEnumerable<string> files)
    {
        Nodes.Clear();
        ApplyStoredNesting();
        _looseFiles = (root, files as IReadOnlyList<string> ?? files.ToArray());
        foreach (var node in ExplorerNode.FromFiles(root, _looseFiles.Value.Files, null, NestingMode)) Nodes.Add(node);
    }

    /// <summary>
    /// A solution appears as one node above its projects, which are in its solution folders as in Visual Studio; an opened
    /// project file appears on its own. A reload, such as the one after each build, keeps the nodes that were expanded and
    /// selected. Projects are listed by name, pinned ones first, without those the <see cref="ProjectView"/> leaves out.
    /// </summary>
    public void Rebuild(bool keepState)
    {
        var state = ExplorerNode.CaptureState(Nodes);
        var marked = _marked.ToArray();
        Nodes.Clear();
        ApplyStoredNesting();
        if (_projects.Count > 0) _looseFiles = null;
        var filter = Filter.Trim();
        if (ShowsFolder && _host.WorkspacePath is { } opened)
        {
            AddFolder(opened, filter);
            RefreshProjectViewState();
            Arrange();
            return;
        }
        var nesting = NestingMode;
        var view = EffectiveProjectView;
        var projects = _projects
            .Where(project => view.IsShown(project.ProjectPath))
            .Select(project => filter.Length == 0 ? ExplorerNode.ForProject(project, nesting) : Filtered(project, filter, nesting))
            .OfType<ExplorerNode>()
            .ToArray();
        var (children, loadedDetail) = WithUnloadedProjects(projects, view, filter.Length > 0);
        RefreshProjectViewState();
        var hasRows = children.Length > 0 || (filter.Length > 0 && Added?.HasFoundIn(projectPath: null) == true);
        if (_host.WorkspacePath is { } workspace && hasRows && !Path.GetExtension(workspace).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            Nodes.Add(ExplorerNode.ForSolution(workspace, children, SolutionPath, loadedDetail, SolutionFolders));
        }
        else
        {
            foreach (var project in children)
            {
                Nodes.Add(project);
            }
        }

        Arrange();

        void Arrange()
        {
            // A filtered tree shows every match; the unfiltered layout comes back when the filter is cleared.
            if (filter.Length > 0) ExplorerNode.ExpandAll(Nodes);
            else if (keepState) ExplorerNode.RestoreState(Nodes, state);
            if (filter.Length > 0 || keepState) MarkAgain(marked);
        }
    }

    private ExplorerNode? Filtered(WorkspaceProject project, string filter, FileNestingMode nesting)
    {
        var hasFound = Added?.HasFoundIn(project.ProjectPath) == true;

        return ExplorerNode.ForFilteredProject(project, filter, nesting) ?? (hasFound ? ExplorerNode.ForProjectWithoutMatches(project) : null);
    }

    /// <summary>
    /// The project nodes with the solution's unloaded projects among them, in the tree's order, and the solution node's
    /// "3 of 12 projects loaded" when some are left out. A filtered tree lists matches only, so it leaves them out.
    /// </summary>
    private (ExplorerNode[] Children, string? Detail) WithUnloadedProjects(ExplorerNode[] projects, ProjectView view, bool filtered)
    {
        ExplorerNode[] Ordered(IEnumerable<ExplorerNode> nodes)
        {
            var listed = nodes.ToArray();
            foreach (var node in listed)
                node.IsPinned = view.IsPinned(node.Path);
            return InTreeOrder(listed);
        }
        var loaded = _projects.Select(project => project.ProjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unloaded = SolutionProjects.Where(path => !loaded.Contains(path)).ToArray();
        if (unloaded.Length == 0)
            return (Ordered(projects), filtered || projects.Length == _projects.Count ? null : $"{projects.Length} of {_projects.Count} projects");
        var detail = $"{SolutionProjects.Count(loaded.Contains)} of {SolutionProjects.Count} projects loaded";
        return (Ordered(filtered ? projects : projects.Concat(unloaded.Where(view.IsShown).Select(ExplorerNode.ForUnloadedProject))), detail);
    }

    /// <summary>Empties the tree and forgets the filter, as when the solution closes or another one starts loading.</summary>
    public void Clear()
    {
        _stateBeforeFilter = null; Filter = "";
        _looseFiles = null;
        _otherView = null;
        StopWatchingFolder();
        Nodes.Clear();
        IsProjectListOpen = false;
        UseProjectView(ProjectView.Everything, workspacePath: null);
    }
}
