using System.Collections.ObjectModel;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

/// <summary>Projects listed by name, pinned to the top, focused on and hidden in Solution Explorer.</summary>
public sealed class ProjectViewExplorerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Shop");
    private static readonly string Workspace = Path.Combine(Root, "Shop.sln");
    private static string PathOf(string name) => Path.Combine(Root, name, name + ".csproj");

    private static WorkspaceProject Project(string name, string[] files, params string[] references) =>
        new(name.ToLowerInvariant(), name, PathOf(name), "net10.0", null, true,
            files.Select(file => new WorkspaceFile(Path.Combine(Root, name, file), Path.GetFileName(file), "Compile")).ToArray(),
            Dependencies: references.Select(reference => new ProjectDependency("Project", reference, Path: PathOf(reference))).ToArray());

    private static (SolutionExplorerViewModel Explorer, Host Host) Open(params string[] unloaded)
    {
        var host = new Host { WorkspacePath = Workspace };
        var projects = new ObservableCollection<WorkspaceProject>
        {
            Project("Web", ["Start.cs"], "library"), Project("App", ["Program.cs"], "Library"), Project("Library", ["Catalog.cs"], "Core"), Project("Core", ["Money.cs"])
        };
        var explorer = new SolutionExplorerViewModel(host, projects, new FakeDesktop(), new FakeDesktop())
        {
            SolutionProjects = [.. projects.Select(project => project.ProjectPath), .. unloaded.Select(PathOf)],
            SolutionPath = host.WorkspacePath
        };
        explorer.UseProjectView(ProjectView.Everything, Workspace);
        explorer.AttachFileOperations();
        explorer.Rebuild(keepState: false);
        return (explorer, host);
    }

    private static string[] Names(SolutionExplorerViewModel explorer) => [.. Assert.Single(explorer.Nodes).Children.Select(node => node.Name)];

    private static void Select(SolutionExplorerViewModel explorer, string name) =>
        explorer.SelectedNode = Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Name == name);

    [Fact]
    public void ProjectsAreListedByNameWhateverTheSolutionsOrder()
    {
        var (explorer, _) = Open("Billing");
        Assert.Equal(["App", "Billing", "Core", "Library", "Web"], Names(explorer));
        Assert.True(explorer.CanChooseShownProjects);
        Assert.False(explorer.IsProjectViewNarrowed);
    }

    [Fact]
    public void APinnedProjectComesFirstAndKeepsTheSelection()
    {
        var (explorer, _) = Open();
        var saved = new List<ProjectView>();
        explorer.ProjectViewChanged += (workspace, view) =>
        {
            Assert.Equal(Workspace, workspace);
            saved.Add(view);
        };
        var web = Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Name == "Web");
        web.IsSelected = true;
        explorer.SelectedNode = web;
        Assert.Equal("Pin to top", explorer.PinLabel);

        explorer.TogglePinCommand.Execute(null);

        Assert.Equal(["Web", "App", "Core", "Library"], Names(explorer));
        var pinned = Assert.Single(explorer.Nodes).Children[0];
        Assert.True(pinned.IsPinned);
        Assert.True(pinned.IsSelected);
        Assert.Equal([PathOf("Web")], Assert.Single(saved).Pinned);

        Select(explorer, "Web");
        Assert.Equal("Unpin from top", explorer.PinLabel);
        explorer.ShowOnlyPinned = true;
        Assert.Equal(["Web"], Names(explorer));
        Assert.Equal("1 of 4 projects shown", explorer.ProjectViewSummary);

        Select(explorer, "Web");
        explorer.TogglePinCommand.Execute(null);
        Assert.Equal(["App", "Core", "Library", "Web"], Names(explorer));
        Assert.False(explorer.ShowOnlyPinned);
        Assert.False(explorer.HasPinnedProjects);
    }

    [Fact]
    public void FocusShowsAProjectAloneOrWithEverythingItReferences()
    {
        var (explorer, host) = Open("Billing");
        Select(explorer, "App");

        explorer.FocusOnProjectCommand.Execute(null);

        Assert.Equal(["App"], Names(explorer));
        Assert.Contains("only App", host.Status, StringComparison.Ordinal);
        Assert.Equal("1 of 5 projects shown", explorer.ProjectViewSummary);

        Select(explorer, "App");
        explorer.FocusOnProjectAndReferencesCommand.Execute(null);
        // Core comes through Library.
        Assert.Equal(["App", "Core", "Library"], Names(explorer));

        explorer.ShowAllProjectsCommand.Execute(null);
        Assert.Equal(5, Names(explorer).Length);
        Assert.False(explorer.IsProjectViewNarrowed);
    }

    [Fact]
    public void AFilterSearchesTheProjectsShownAndSaysSo()
    {
        var (explorer, _) = Open();
        explorer.FocusOnProjects([PathOf("App")]);
        explorer.Filter = "Catalog";
        Assert.True(explorer.ShowNoMatches);
        Assert.Contains("projects shown", explorer.NoMatchesText, StringComparison.Ordinal);

        explorer.ShowAllProjectsCommand.Execute(null);
        Assert.Equal(["Library"], Names(explorer));
        Assert.Equal("No files match the filter", explorer.NoMatchesText);
    }

    [Fact]
    public void FindingAFileOfAHiddenProjectShowsThatProject()
    {
        var (explorer, _) = Open();
        Select(explorer, "Library");
        explorer.HideProjectCommand.Execute(null);
        Assert.Equal(["App", "Core", "Web"], Names(explorer));

        Assert.True(explorer.Reveal(Path.Combine(Root, "Library", "Catalog.cs")));

        Assert.Equal(["App", "Core", "Library", "Web"], Names(explorer));
    }

    [Fact]
    public void TheListTicksPinsAndFiltersAndKeepsOneProject()
    {
        var (explorer, host) = Open("Billing");
        explorer.IsProjectListOpen = true;
        Assert.Equal(["App", "Billing", "Core", "Library", "Web"], explorer.ProjectRows.Select(row => row.Name));
        Assert.All(explorer.ProjectRows, row => Assert.True(row.IsShown));
        Assert.False(explorer.ProjectRows[1].IsLoaded);
        Assert.Equal("Core", explorer.ProjectRows[2].Folder);

        var rows = explorer.ProjectRows;
        rows[4].IsPinned = true;
        rows[0].IsShown = false;
        // The rows stay where they are, so the next click lands where it was aimed.
        Assert.Same(rows, explorer.ProjectRows);
        Assert.Equal(["Web", "Billing", "Core", "Library"], Names(explorer));
        Assert.Equal("Unpin Web", rows[4].PinToolTip);

        explorer.FocusOnProjects([PathOf("Core")]);
        Assert.Equal([false, false, true, false, false], rows.Select(row => row.IsShown));
        rows[2].IsShown = false;
        Assert.True(rows[2].IsShown);
        Assert.Contains("At least one", host.Status, StringComparison.Ordinal);
        rows[3].IsShown = true;
        Assert.Equal(["Core", "Library"], Names(explorer));

        explorer.ProjectListFilter = "lib";
        Assert.Equal(["Library"], explorer.ProjectRows.Select(row => row.Name));
        explorer.ProjectListFilter = "zzz";
        Assert.True(explorer.HasNoProjectRows);
        explorer.CloseProjectListCommand.Execute(null);
        Assert.Empty(explorer.ProjectRows);
    }

    [Fact]
    public void ClosingTheSolutionForgetsTheViewWithoutSavingThat()
    {
        var (explorer, _) = Open();
        explorer.FocusOnProjects([PathOf("App")]);
        var saves = 0;
        explorer.ProjectViewChanged += (_, _) => saves++;

        explorer.Clear();

        Assert.Same(ProjectView.Everything, explorer.ProjectView);
        Assert.Equal(0, saves);

        // Until the next solution's view is read there is none to change: saving would replace what one of the two has.
        explorer.ToggleOnlyPinnedCommand.Execute(null);
        Assert.Equal(0, saves);
    }

    private sealed class Host : ISolutionExplorerHost
    {
        public string? WorkspacePath { get; set; }
        public string Status { get; private set; } = "";
        public string? StartupProjectPath => null;
        public void SetStartupProject(WorkspaceProject project) { }
        public event Action? DocumentsChanged { add { } remove { } }
        public IReadOnlyList<string> WorkspaceFiles => [];
        public IReadOnlyList<string> OpenDocumentPaths => [];
        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>();
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        public IUserDialogService Dialogs => new FakeDialogs();
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) => Status = status;
        public Task NavigateAsync(string path, int line, int column) => Task.CompletedTask;
        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
