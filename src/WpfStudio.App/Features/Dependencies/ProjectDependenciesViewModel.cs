using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects.Dependencies;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.Features.Dependencies;

/// <summary>What Tools > Project dependencies needs from the shell.</summary>
public interface IProjectDependenciesHost
{
    WorkspaceSnapshot? Workspace { get; }
    /// <summary>Cancelled when the shell closes.</summary>
    CancellationToken Lifetime { get; }
    void ShowStatus(string status);
    /// <summary>Open XAML documents, whose unsaved text the worker reads instead of their files.</summary>
    IReadOnlyList<XamlDocumentOverlay> OpenXamlOverlays();
    Task<ProjectDependencyUseResult> GetProjectDependencyUseAsync(ProjectDependencyUseRequest request, CancellationToken cancellationToken);
    /// <summary>The project file's text as the change review will compare it. Throws when its tab has unsaved edits.</summary>
    Task<string> ReadProjectFileAsync(string projectPath);
    /// <summary>Shows the project file change for review and, when accepted, applies and saves it. False when declined.</summary>
    Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string notes);
    /// <summary>Restores the project with <c>dotnet restore</c>, its output in the Output pane. Throws when the restore fails.</summary>
    Task RestoreProjectAsync(string projectPath);
    /// <summary>A project file changed: the project model and the language worker read it again.</summary>
    void ProjectFilesChanged(string status);
    /// <summary>The overlay opened or closed, or another overlay over it closed: the designer's native preview must stay out of its way.</summary>
    void DependenciesOverlayChanged();
}

/// <summary>An entry of the project dropdown; a null path stands for all projects.</summary>
public sealed record DependencyProjectChoice(string Name, string? ProjectPath)
{
    public override string ToString() => Name;
}

/// <summary>
/// Tools > Project dependencies: each project's references and what they bring in, read from the last restore; "why is this
/// here" for any package; which of a project's own references appear unused, from the language worker; and removing one
/// through the change review. Everything is read when the overlay opens or Refresh is pressed, one project at a time, and
/// stops when the overlay closes.
/// </summary>
public sealed partial class ProjectDependenciesViewModel : ObservableObject
{
    private readonly IProjectDependenciesHost _host;
    // What is known for each project of the current workspace, by project file; kept while the overlay is closed.
    private readonly Dictionary<string, ProjectDependencyReport> _reports = new(StringComparer.OrdinalIgnoreCase);
    private WorkspaceSnapshot? _workspace;
    private CancellationTokenSource? _run;
    private long _generation;
    private bool _choosing;

    public ProjectDependenciesViewModel(IProjectDependenciesHost host) => _host = host;

    public ObservableCollection<DependencyProjectChoice> Projects { get; } = [];
    public ObservableCollection<DependencyTreeNode> Roots { get; } = [];
    /// <summary>The ways the selected package reaches its project, shortest first.</summary>
    public ObservableCollection<string> WhyPaths { get; } = [];
    /// <summary>The newest check, for callers that wait for it.</summary>
    public Task Checking { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value)
    {
        if (!value) _run?.Cancel();
        _host.DependenciesOverlayChanged();
    }

    [ObservableProperty]
    public partial DependencyProjectChoice? SelectedProject { get; set; }

    partial void OnSelectedProjectChanged(DependencyProjectChoice? value)
    {
        if (!_choosing && IsOpen) Start(refresh: false);
    }

    /// <summary>Shows only references that are, or bring in, a package or project whose name contains this text.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => ShowTree();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial DependencyTreeNode? SelectedNode { get; set; }

    partial void OnSelectedNodeChanged(DependencyTreeNode? value) => ShowWhy(value);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(StopCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>How many references appear unused in the projects shown.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    public partial string WhyTitle { get; set; } = "";

    [ObservableProperty]
    public partial string? WhyNote { get; set; }

    // ------------------------------------------------------------------ Opening and checking

    [RelayCommand]
    private void Open()
    {
        if (_host.Workspace is not { } workspace)
        {
            _host.ShowStatus("Open a solution to see its project dependencies");
            return;
        }
        if (!ReferenceEquals(workspace, _workspace))
        {
            // Another solution, or the same one loaded again: what was known may no longer hold.
            _workspace = workspace;
            _reports.Clear();
            ChooseProjects(workspace);
        }
        IsOpen = true;
        Start(refresh: false);
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Reads the restore files of the projects shown again and checks every reference again.</summary>
    [RelayCommand]
    private void Refresh()
    {
        if (_workspace is not null) Start(refresh: true);
    }

    private bool CanStop() => IsBusy;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _run?.Cancel();

    private void ChooseProjects(WorkspaceSnapshot workspace)
    {
        var previous = SelectedProject?.ProjectPath;
        _choosing = true;
        try
        {
            Projects.Clear();
            Projects.Add(new("All projects", null));
            foreach (var project in LoadedProjects(workspace).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)) Projects.Add(new(project.Name, project.ProjectPath));
            SelectedProject = Projects.FirstOrDefault(choice => choice.ProjectPath is not null && string.Equals(choice.ProjectPath, previous, StringComparison.OrdinalIgnoreCase)) ?? Projects[0];
        }
        finally
        {
            _choosing = false;
        }
    }

    private static IEnumerable<WorkspaceProject> LoadedProjects(WorkspaceSnapshot workspace) =>
        workspace.Projects.DistinctBy(project => project.ProjectPath, StringComparer.OrdinalIgnoreCase);

    /// <summary>The projects the dropdown shows: the chosen one, or all of them in solution order.</summary>
    private WorkspaceProject[] Scope() => _workspace is null ? []
        : LoadedProjects(_workspace).Where(project => SelectedProject?.ProjectPath is not { } chosen || string.Equals(project.ProjectPath, chosen, StringComparison.OrdinalIgnoreCase)).ToArray();

    private void Start(bool refresh)
    {
        _run?.Cancel();
        var run = _run = CancellationTokenSource.CreateLinkedTokenSource(_host.Lifetime);
        var generation = ++_generation;
        var scope = Scope();
        if (refresh) foreach (var project in scope) _reports.Remove(project.ProjectPath);
        ShowTree();
        Checking = CheckAsync(scope, generation, run);
    }

    /// <summary>Reads the restore files not read yet, off the UI thread, then asks the worker about each project not checked yet.</summary>
    private async Task CheckAsync(IReadOnlyList<WorkspaceProject> scope, long generation, CancellationTokenSource run)
    {
        var token = run.Token;
        bool Current() => generation == _generation;
        IsBusy = true;
        Progress = 0;
        Status = "";
        try
        {
            var unread = scope.Where(project => !_reports.ContainsKey(project.ProjectPath)).ToArray();
            if (unread.Length > 0)
            {
                Status = unread.Length == 1 ? "Reading the restore file…" : $"Reading {unread.Length} restore files…";
                var read = await Task.Run(() => unread.Select(project => ProjectDependencyAnalysis.Read(project, token)).ToArray(), token);
                if (!Current()) return;
                foreach (var report in read) _reports[report.ProjectPath] = report;
                ShowTree();
            }
            var pending = scope.Select(project => _reports[project.ProjectPath]).Where(report => !report.IsChecked).ToArray();
            for (int index = 0; index < pending.Length; index++)
            {
                var report = pending[index];
                Status = pending.Length == 1 ? $"Checking what {report.ProjectName} uses…" : $"Checking what {report.ProjectName} uses ({index + 1} of {pending.Length})…";
                Progress = (double)index / pending.Length;
                var row = ProjectRow(report.ProjectPath);
                if (row is not null) row.IsChecking = true;
                ProjectDependencyReport result;
                try
                {
                    var use = await _host.GetProjectDependencyUseAsync(new(report.ProjectPath, _host.OpenXamlOverlays()), token);
                    result = await Task.Run(() => ProjectDependencyAnalysis.Check(report, use), token);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    result = ProjectDependencyAnalysis.Unchecked(report, "The language service could not check it: " + exception.Message);
                }
                finally
                {
                    if (row is not null) row.IsChecking = false;
                }
                if (!Current()) return;
                _reports[report.ProjectPath] = result;
                Update(result);
            }
            Status = "";
        }
        catch (OperationCanceledException)
        {
            if (Current()) Status = "Stopped. Projects not checked yet show no verdict; Refresh checks them.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (Current()) Status = "The dependencies could not be read: " + exception.Message;
        }
        finally
        {
            if (Current())
            {
                IsBusy = false;
                Progress = 0;
                Summary = ProjectDependencyAnalysis.Summary(ShownReports());
            }
            if (ReferenceEquals(_run, run)) _run = null;
            run.Dispose();
        }
    }

    private ProjectDependencyReport[] ShownReports() => Scope().Select(project => _reports.GetValueOrDefault(project.ProjectPath)).OfType<ProjectDependencyReport>().ToArray();

    // ------------------------------------------------------------------ The tree

    private bool Matches(string name) => Filter.Trim() is not { Length: > 0 } filter || name.Contains(filter, StringComparison.OrdinalIgnoreCase);

    /// <summary>A reference is shown when the filter is empty, or it or something it brings in matches.</summary>
    private bool Shows(ProjectDependencyReport report, ProjectDependencyEntry entry) => Matches(entry.Name) || Leads(report, entry.Name);

    /// <summary>Whether a package or project brings in a match, in any framework's graph.</summary>
    private bool Leads(ProjectDependencyReport report, string name) =>
        GraphsWith(report, name).Any(target => target.Closure(name).Any(Matches));

    /// <summary>The frameworks' graphs that have the package or project; each framework can bring in different things.</summary>
    private static DependencyTarget[] GraphsWith(ProjectDependencyReport report, string name) =>
        report.Targets.Where(target => target.Find(name) is not null).ToArray();

    private void ShowTree()
    {
        SelectedNode = null;
        Roots.Clear();
        bool filtering = Filter.Trim().Length > 0;
        var scope = Scope();
        foreach (var project in scope)
        {
            if (!_reports.TryGetValue(project.ProjectPath, out var report))
            {
                Roots.Add(new DependencyTreeNode(DependencyNodeKind.Project, project.Name, project.ProjectPath) { Icon = "Layers", Detail = "reading…" });
                continue;
            }
            bool wholeProject = Matches(report.ProjectName);
            if (filtering && !wholeProject && !report.References.Any(entry => Shows(report, entry))) continue;
            var path = report.ProjectPath;
            var row = new DependencyTreeNode(DependencyNodeKind.Project, report.ProjectName, path, _ => ReferenceRows(path, wholeProject)) { Icon = "Layers" };
            row.IsExpanded = filtering || scope.Length == 1;
            Describe(row, report);
            row.Selected += RowSelected;
            Roots.Add(row);
        }
        Summary = ProjectDependencyAnalysis.Summary(ShownReports());
    }

    private DependencyTreeNode[] ReferenceRows(string projectPath, bool wholeProject)
    {
        if (!_reports.TryGetValue(projectPath, out var report)) return [];
        bool filtering = Filter.Trim().Length > 0;
        return report.References.Where(entry => wholeProject || Shows(report, entry)).Select(entry =>
        {
            var row = new DependencyTreeNode(DependencyNodeKind.Reference, entry.Name, projectPath, parent => Brought(projectPath, parent.Name))
                { Icon = entry.IsProject ? "Layers" : "Package" };
            row.Show(entry);
            // A reference shown for what it brings in opens on it.
            row.IsExpanded = filtering && !wholeProject && !Matches(entry.Name);
            row.Selected += RowSelected;
            return row;
        }).ToArray();
    }

    /// <summary>
    /// What a package or project brings in, as rows, merged over the frameworks that have it; a row that not all of them bring
    /// in names the ones that do. With a filter, only those that lead to a match.
    /// </summary>
    private DependencyTreeNode[] Brought(string projectPath, string name)
    {
        if (!_reports.TryGetValue(projectPath, out var report)) return [];
        var graphs = GraphsWith(report, name);
        if (graphs.Length == 0) return [];
        return graphs.SelectMany(target => target.ChildrenOf(name).Select(child => (Target: target, Child: child)))
            .GroupBy(item => item.Child.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => Matches(group.Key) || group.Any(item => item.Target.Closure(item.Child.Name).Any(Matches)))
            .Select(group =>
            {
                var child = group.First().Child;
                var versions = string.Join(", ", group.Select(item => item.Child.Version).Distinct(StringComparer.OrdinalIgnoreCase));
                var frameworks = group.Select(item => item.Target).Distinct().ToArray();
                var detail = frameworks.Length == graphs.Length ? versions : $"{versions} · {string.Join(", ", frameworks.Select(target => target.Framework))} only";
                var row = new DependencyTreeNode(DependencyNodeKind.Transitive, child.Name, projectPath, parent => Brought(projectPath, parent.Name))
                    { Icon = child.IsProject ? "Layers" : "Package", Detail = detail };
                row.Selected += RowSelected;
                return row;
            }).ToArray();
    }

    private DependencyTreeNode? ProjectRow(string projectPath) =>
        Roots.FirstOrDefault(row => row.Kind == DependencyNodeKind.Project && string.Equals(row.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase));

    private static void Describe(DependencyTreeNode row, ProjectDependencyReport report)
    {
        var frameworks = string.Join(", ", report.Targets.Select(target => target.Framework));
        int unused = report.CountOf(DependencyVerdict.AppearsUnused);
        var state = !report.IsChecked ? "not checked yet" : unused == 0 ? "" : unused == 1 ? "1 appears unused" : $"{unused} appear unused";
        row.Detail = string.Join(" · ", new[] { frameworks, state }.Where(part => part.Length > 0));
        row.Reason = report.CheckStatus ?? report.Note;
        row.HasWarning = row.Reason is not null;
    }

    /// <summary>Shows a project's new verdicts on rows that exist; rows made later read them from the report.</summary>
    private void Update(ProjectDependencyReport report)
    {
        if (ProjectRow(report.ProjectPath) is not { } row)
        {
            Summary = ProjectDependencyAnalysis.Summary(ShownReports());
            return;
        }
        Describe(row, report);
        foreach (var child in row.MadeChildren)
            if (report.References.FirstOrDefault(entry => string.Equals(entry.Name, child.Name, StringComparison.OrdinalIgnoreCase)) is { } entry) child.Show(entry);
        Summary = ProjectDependencyAnalysis.Summary(ShownReports());
        if (SelectedNode is { } selected && string.Equals(selected.ProjectPath, report.ProjectPath, StringComparison.OrdinalIgnoreCase)) RemoveCommand.NotifyCanExecuteChanged();
    }

    private void RowSelected(object? sender, EventArgs e)
    {
        if (sender is DependencyTreeNode row) SelectedNode = row;
    }

    // ------------------------------------------------------------------ Why is this here?

    private void ShowWhy(DependencyTreeNode? row)
    {
        WhyPaths.Clear();
        WhyNote = null;
        WhyTitle = "";
        if (row is null || row.Kind == DependencyNodeKind.Project || !_reports.TryGetValue(row.ProjectPath, out var report)) return;
        WhyTitle = "WHY IT IS HERE";
        var targets = report.Targets.Where(target => target.Find(row.Name) is not null).ToArray();
        if (targets.Length == 0)
        {
            WhyNote = "It is not in the project's restore graph.";
            return;
        }
        bool truncated = false;
        foreach (var target in targets)
        {
            var why = target.Why(row.Name);
            truncated |= why.Truncated;
            // In a project with several frameworks each path says whose graph it is, also when only one has the package.
            var prefix = report.Targets.Count > 1 ? target.Framework + ": " : "";
            foreach (var path in why.Paths)
                WhyPaths.Add(prefix + (path.Count == 1 ? $"{path[0]} (the project file references it)" : string.Join(" → ", path)));
        }
        if (WhyPaths.Count == 0) WhyNote = "Only references the SDK adds bring it in.";
        else if (truncated) WhyNote = "There are more ways than these; the shortest are listed.";
    }

    // ------------------------------------------------------------------ Remove reference…

    private bool CanRemove() => !IsBusy && SelectedNode is { Kind: DependencyNodeKind.Reference, Entry: not null };

    /// <summary>
    /// Takes the selected reference out of its project file through the change review, the way Solution Explorer edits project
    /// references, then restores the project so the graph matches the file.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        if (SelectedNode is not { Entry: { } entry } row || !_reports.TryGetValue(row.ProjectPath, out var report)) return;
        var projectPath = report.ProjectPath;
        try
        {
            var editor = new ProjectFileEditor(projectPath, await _host.ReadProjectFileAsync(projectPath));
            var change = entry.IsProject ? entry.ProjectPath is { } referenced ? editor.RemoveItems([referenced]) : null : editor.RemoveDependencyPackageReference(entry.Name);
            if (change is null)
            {
                Status = $"{report.ProjectName}'s own project file does not reference {entry.Name}. It may come from Directory.Build.props or another imported file; remove it there.";
                return;
            }
            var verdict = entry.Verdict switch
            {
                DependencyVerdict.AppearsUnused => "It appears unused: ",
                DependencyVerdict.CannotTell => "Whether it is used cannot be told: ",
                DependencyVerdict.Used => "It is used: ",
                _ => "It has not been checked.",
            };
            var notes = verdict + (entry.Verdict == DependencyVerdict.NotChecked ? "" : entry.Reason) + Environment.NewLine
                + "Use by reflection, or by name at run time, is not visible. After the change is applied the project is restored.";
            bool applied = await _host.ReviewAndApplyAsync($"Remove {entry.Name} from {report.ProjectName}", [change], notes);
            _host.DependenciesOverlayChanged();
            if (!applied)
            {
                Status = "Nothing was removed.";
                return;
            }
        }
        // An unsaved or changed project file, one that is no XML, or one that cannot be written: say so here, where the user is looking.
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Status = exception.Message;
            return;
        }

        _run?.Cancel();
        var generation = ++_generation;
        IsBusy = true;
        Status = $"Restoring {report.ProjectName}…";
        string? problem = null;
        try
        {
            await _host.RestoreProjectAsync(projectPath);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            problem = exception.Message;
        }
        _host.ProjectFilesChanged($"{entry.Name} removed from {report.ProjectName}");
        // The graph is read again now; the check waits for Refresh, once the language service has the changed project.
        var project = _workspace is null ? null : LoadedProjects(_workspace).FirstOrDefault(item => string.Equals(item.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase));
        if (project is not null)
        {
            try
            {
                _reports[projectPath] = await Task.Run(() => ProjectDependencyAnalysis.Read(project, _host.Lifetime), _host.Lifetime);
            }
            catch (OperationCanceledException)
            {
                _reports.Remove(projectPath);
            }
        }
        // Refresh, or another project chosen meanwhile, started a newer run that owns the tree and the busy state now.
        if (generation != _generation) return;
        IsBusy = false;
        ShowTree();
        Status = problem is null
            ? $"{entry.Name} was removed from {report.ProjectName} and the project restored. Press Refresh to check it again once it has reloaded."
            : $"{entry.Name} was removed from {report.ProjectName}, but the restore failed: {problem}";
    }
}
