using System.Collections.ObjectModel;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects;

namespace WpfStudio.Shell.Tests;

/// <summary>Projects grouped in the solution's folders in Solution Explorer, as Visual Studio groups them.</summary>
public sealed class SolutionFolderExplorerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Shop");
    private static readonly string Workspace = Path.Combine(Root, "Shop.sln");
    private static string PathOf(string name) => Path.Combine(Root, name, name + ".csproj");
    private static string FileOf(string name) => Path.Combine(Root, name, name + "Main.cs");

    private static WorkspaceProject Project(string name) => new(name, name, PathOf(name), "net10.0", null, true, [new WorkspaceFile(FileOf(name), name + "Main.cs", "Compile")]);

    /// <summary>App and Core in src, Packer in src/Tools, App.Tests in tests, Billing (not loaded) in tests, and Loose in no folder.</summary>
    private static SolutionExplorerViewModel Open()
    {
        var projects = new ObservableCollection<WorkspaceProject> { Project("Loose"), Project("App.Tests"), Project("Packer"), Project("Core"), Project("App") };
        var explorer = new SolutionExplorerViewModel(new Host { WorkspacePath = Workspace }, projects, new FakeDesktop(), new FakeDesktop())
        {
            SolutionProjects = [.. projects.Select(project => project.ProjectPath), PathOf("Billing")],
            SolutionPath = Workspace,
            SolutionFolders = new Dictionary<string, string>
            {
                // The solution file can write a path in another case than MSBuild.
                [PathOf("App").ToUpperInvariant()] = "src",
                [PathOf("Core")] = "src",
                [PathOf("Packer")] = "src/Tools",
                [PathOf("App.Tests")] = "tests",
                [PathOf("Billing")] = "tests"
            }
        };
        explorer.UseProjectView(ProjectView.Everything, Workspace);
        explorer.AttachFileOperations();
        explorer.Rebuild(keepState: false);
        return explorer;
    }

    /// <summary>The solution folders and projects below the solution, indented by how deep they are; a closed folder is marked.</summary>
    private static string[] Tree(SolutionExplorerViewModel explorer)
    {
        var lines = new List<string>();
        void Add(ExplorerNode node, int depth)
        {
            lines.Add(new string(' ', depth * 2) + node.Name + (node.IsSolutionFolder ? node.IsExpanded ? "/" : "/ (closed)" : ""));
            if (node.IsSolutionFolder)
                foreach (var child in node.Children)
                    Add(child, depth + 1);
        }
        foreach (var node in Assert.Single(explorer.Nodes).Children)
            Add(node, 0);
        return [.. lines];
    }

    private static ExplorerNode Node(SolutionExplorerViewModel explorer, string name)
    {
        static IEnumerable<ExplorerNode> All(IEnumerable<ExplorerNode> nodes) => nodes.SelectMany(node => All(node.Children).Prepend(node));
        return Assert.Single(All(explorer.Nodes), node => node.Name == name);
    }

    [Fact]
    public void ProjectsAreUnderTheirFoldersWithFoldersFirst()
    {
        var explorer = Open();

        Assert.Equal(["src/", "  Tools/", "    Packer", "  App", "  Core", "tests/", "  App.Tests", "  Billing", "Loose"], Tree(explorer));
        // The projects are counted, not the folders.
        Assert.Equal("5 of 6 projects loaded", explorer.Nodes[0].Detail);
        Assert.True(Node(explorer, "Billing").IsUnloaded);

        var folder = Node(explorer, "src");
        Assert.True(folder.IsFolder);
        Assert.Equal("Folder", folder.IconKind);
        // It is in the solution file only, so nothing that needs a place on disk or a project is offered for it.
        Assert.False(folder.HasLocation || folder.IsContainer || folder.IsProjectItem || folder.CanBuild || folder.CanOpen || folder.CanPasteInto);
        Assert.Null(folder.Directory);
    }

    [Fact]
    public void ASolutionWithoutFoldersKeepsItsProjectsAtTheTop()
    {
        var explorer = Open();
        explorer.SolutionFolders = null;
        explorer.Rebuild(keepState: true);
        Assert.Equal(["App", "App.Tests", "Billing", "Core", "Loose", "Packer"], Tree(explorer));
    }

    [Fact]
    public void AClosedFolderStaysClosedAndANewOneOpens()
    {
        var explorer = Open();
        Node(explorer, "Tools").IsExpanded = false;
        Node(explorer, "tests").IsExpanded = false;

        explorer.SolutionFolders = new Dictionary<string, string>(explorer.SolutionFolders!) { [PathOf("Loose")] = "extra" };
        explorer.Rebuild(keepState: true);

        string[] expected = ["extra/", "  Loose", "src/", "  Tools/ (closed)", "    Packer", "  App", "  Core", "tests/ (closed)", "  App.Tests", "  Billing"];
        Assert.Equal(expected, Tree(explorer));

        // A filter shows its matches in their folders, and only those; without it the tree is as it was.
        explorer.Filter = "PackerMain";
        Assert.Equal(["src/", "  Tools/", "    Packer"], Tree(explorer));
        explorer.Filter = "";
        Assert.Equal(expected, Tree(explorer));
    }

    [Fact]
    public void FoldersOfOneNameInDifferentFoldersAreToldApart()
    {
        var explorer = Open();
        explorer.SolutionFolders = new Dictionary<string, string> { [PathOf("App")] = "src/Common", [PathOf("App.Tests")] = "tests/Common" };
        explorer.Rebuild(keepState: false);
        explorer.Nodes[0].Children[1].Children[0].IsExpanded = false;

        explorer.Rebuild(keepState: true);

        Assert.Equal(["src/", "  Common/", "    App", "tests/", "  Common/ (closed)", "    App.Tests", "Billing", "Core", "Loose", "Packer"], Tree(explorer));
    }

    [Fact]
    public void APinnedProjectIsAboveTheFoldersAndGoesBackIntoItsOwn()
    {
        var explorer = Open();
        var packer = Node(explorer, "Packer");
        packer.IsSelected = true;
        explorer.SelectedNode = packer;

        explorer.TogglePinCommand.Execute(null);

        // Tools has nothing left to show.
        Assert.Equal(["Packer", "src/", "  App", "  Core", "tests/", "  App.Tests", "  Billing", "Loose"], Tree(explorer));
        Assert.True(Node(explorer, "Packer").IsSelected);

        Node(explorer, "src").IsExpanded = false;
        explorer.SelectedNode = Node(explorer, "Packer");
        explorer.TogglePinCommand.Execute(null);

        // The closed folder opens, since the selected project is in it again.
        Assert.Equal(["src/", "  Tools/", "    Packer", "  App", "  Core", "tests/", "  App.Tests", "  Billing", "Loose"], Tree(explorer));
        Assert.True(Node(explorer, "Packer").IsSelected);
    }

    [Fact]
    public void AProjectAndAFileAreFoundInClosedFolders()
    {
        var explorer = Open();
        Node(explorer, "src").IsExpanded = false;
        Node(explorer, "Tools").IsExpanded = false;

        Assert.Equal("Packer", explorer.SelectShownProject(PathOf("Packer"))?.Name);
        Assert.True(Node(explorer, "src").IsExpanded && Node(explorer, "Tools").IsExpanded && Node(explorer, "Packer").IsSelected);
        Assert.Null(explorer.SelectShownProject(PathOf("Gone")));

        Node(explorer, "tests").IsExpanded = false;
        Assert.True(explorer.Reveal(FileOf("App.Tests")));
        Assert.True(Node(explorer, "tests").IsExpanded && Node(explorer, "App.TestsMain.cs").IsSelected);
    }

    private sealed class Host : ISolutionExplorerHost
    {
        public string? WorkspacePath { get; set; }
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
        public void ReportStatus(string status) { }
        public Task NavigateAsync(string path, int line, int column) => Task.CompletedTask;
        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
