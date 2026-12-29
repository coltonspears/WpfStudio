using System.Collections.ObjectModel;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Shell.Tests;

/// <summary>Related files nested in the Solution Explorer tree, each test choosing the nesting it is about.</summary>
public sealed class FileNestingExplorerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Nesting");
    private static string At(params string[] parts) => Path.Combine([Root, "Shop", .. parts]);

    private static WorkspaceProject Project(params string[] files) =>
        new("shop", "Shop", At("Shop.csproj"), "net10.0", null, true,
            files.Select(file => new WorkspaceFile(At(file.Split('/')), Path.GetFileName(file), file.EndsWith(".xaml", StringComparison.Ordinal) ? "Page" : "Compile")).ToArray());

    private static (SolutionExplorerViewModel Explorer, Host Host, ObservableCollection<WorkspaceProject> Projects) Open(FileNestingMode mode, params string[] files)
    {
        var host = new Host { WorkspacePath = At("Shop.csproj") };
        var projects = new ObservableCollection<WorkspaceProject> { Project(files) };
        var explorer = new SolutionExplorerViewModel(host, projects, new FakeDesktop(), new FakeDesktop()) { NestingMode = mode };
        explorer.AttachFileOperations();
        explorer.Rebuild(keepState: false);
        return (explorer, host, projects);
    }

    /// <summary>
    /// What a click on a node's arrow does. A project or folder shows "Loading…" until it is first expanded, and expanding
    /// builds its children at once, on the same thread, so there is nothing to wait for; a file's nested files are built
    /// with it. Read a node's children only through this.
    /// </summary>
    private static ExplorerNode Expanded(ExplorerNode node)
    {
        node.IsExpanded = true;
        Assert.True(node.HasLoadedChildren, node.Name + " still shows Loading…");
        Assert.DoesNotContain(node.Children, child => child.Name == "Loading…" && child.Path.Length == 0);
        return node;
    }

    /// <summary>The names of a node's children, in the order the tree lists them, after expanding it.</summary>
    private static string[] Names(ExplorerNode node) => [.. Expanded(node).Children.Select(child => child.Name)];

    private static ExplorerNode ProjectNode(SolutionExplorerViewModel explorer) => Expanded(Assert.Single(explorer.Nodes));

    /// <summary>The child called <paramref name="name"/>, with the parent expanded to show it; the child itself is left as it was.</summary>
    private static ExplorerNode Child(ExplorerNode parent, string name) => Assert.Single(Expanded(parent).Children, node => node.Name == name);

    private static IEnumerable<ExplorerNode> All(IEnumerable<ExplorerNode> nodes) => nodes.SelectMany(node => All(node.Children).Prepend(node));

    [Fact]
    public void FollowsTheActiveFileAndLeavesAFilterAlone()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Views/MainWindow.xaml", "Views/MainWindow.xaml.cs", "App.cs");
        var revealed = new List<string>();
        explorer.Revealed += steps => revealed.Add(string.Join(" > ", steps.Select(step => step.Name)));
        explorer.Track(At("App.cs"));
        Assert.Null(explorer.SelectedNode);

        explorer.TracksActiveFile = true;
        explorer.Track(At("Views", "MainWindow.xaml.cs"));
        explorer.Track(At("Views", "MainWindow.xaml.cs"));
        Assert.Equal(["Shop > Views > MainWindow.xaml > MainWindow.xaml.cs"], revealed);
        Assert.Equal(At("Views", "MainWindow.xaml.cs"), explorer.SelectedNode?.Path);

        explorer.Track(At("App.cs"));
        Assert.Equal(At("App.cs"), explorer.SelectedNode?.Path);
        Assert.Single(All(explorer.Nodes), node => node.IsSelected);

        explorer.Filter = "MainWindow";
        explorer.Track(At("Views", "MainWindow.xaml"));
        Assert.Equal("MainWindow", explorer.Filter);
        Assert.Equal(2, revealed.Count);
    }

    [Fact]
    public void CollapsesEveryProjectAndFolder()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Views/Main/MainWindow.xaml", "App.cs");
        Assert.True(explorer.Reveal(At("Views", "Main", "MainWindow.xaml")));
        explorer.CollapseAllCommand.Execute(null);
        Assert.DoesNotContain(All(explorer.Nodes), node => node.IsExpanded);
    }

    [Fact]
    public void CodeBehindNestsUnderItsXamlWhichStartsCollapsedAndExpands()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Views/MainWindow.xaml", "Views/MainWindow.xaml.cs", "Views/MainViewModel.cs", "Views/MainViewModel.Commands.cs");
        var views = Child(ProjectNode(explorer), "Views");
        // Built when the folder is first expanded, and nested then.
        Assert.False(views.HasLoadedChildren);
        Assert.Equal(["MainViewModel.Commands.cs", "MainViewModel.cs", "MainWindow.xaml"], Names(views));
        var window = Child(views, "MainWindow.xaml");
        Assert.Equal(ExplorerNodeKind.File, window.Kind);
        Assert.Equal(["MainWindow.xaml.cs"], Names(window));
        var codeBehind = window.Children[0];
        Assert.Equal(At("Views", "MainWindow.xaml.cs"), codeBehind.Path);
        Assert.True(codeBehind.IsProjectItem);
        Assert.Equal(At("Shop.csproj"), codeBehind.ProjectPath);
        Assert.Equal(At("Views"), codeBehind.Directory);

        var fresh = Open(FileNestingMode.VisualStudio, "Views/MainWindow.xaml", "Views/MainWindow.xaml.cs").Explorer;
        var collapsed = Child(Child(ProjectNode(fresh), "Views"), "MainWindow.xaml");
        Assert.False(collapsed.IsExpanded);
    }

    [Fact]
    public void ResourcesAndTheirDesignerFilesNestAtTwoLevels()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Properties/Resources.resx", "Properties/Resources.Designer.cs", "appsettings.json", "appsettings.Development.json", "appsettings.Development.Local.json");
        var project = ProjectNode(explorer);
        Assert.Equal("Resources.Designer.cs", Assert.Single(Child(Child(project, "Properties"), "Resources.resx").Children).Name);
        var settings = Child(project, "appsettings.json");
        Assert.Equal("appsettings.Development.Local.json", Assert.Single(Child(settings, "appsettings.Development.json").Children).Name);
    }

    [Fact]
    public void OffShowsEveryFileOnItsOwn()
    {
        var (explorer, _, _) = Open(FileNestingMode.Off, "MainWindow.xaml", "MainWindow.xaml.cs", "Resources.resx", "Resources.Designer.cs");
        var project = ProjectNode(explorer);
        Assert.Equal(["MainWindow.xaml", "MainWindow.xaml.cs", "Resources.Designer.cs", "Resources.resx", "Shop.csproj"], Names(project));
        Assert.All(project.Children, node => Assert.Empty(node.Children));
        Assert.False(explorer.NestRelatedFiles);
    }

    [Fact]
    public void PartialClassFilesNestOnlyInTheirOwnMode()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Shell.cs", "Shell.Tools.cs", "Shell.Tools.Extra.cs");
        Assert.Equal(["Shell.cs", "Shell.Tools.cs", "Shell.Tools.Extra.cs", "Shop.csproj"], Names(ProjectNode(explorer)));

        explorer.NestingMode = FileNestingMode.WithPartialFiles;
        var shell = Child(ProjectNode(explorer), "Shell.cs");
        Assert.Equal("Shell.Tools.Extra.cs", Assert.Single(Child(shell, "Shell.Tools.cs").Children).Name);
    }

    [Fact]
    public void SwitchingModesReNestsKeepingWhatWasExpandedAndSelected()
    {
        var (explorer, host, _) = Open(FileNestingMode.Off, "Views/Shell.cs", "Views/Shell.Tools.cs", "Views/Other.cs");
        var views = Child(ProjectNode(explorer), "Views");
        Child(views, "Shell.Tools.cs").IsSelected = true;

        explorer.ChooseNestingCommand.Execute(FileNestingMode.WithPartialFiles);
        Assert.Equal(FileNestingMode.WithPartialFiles, explorer.NestingMode);
        Assert.Equal("Solution Explorer nests related files and partial-class files", host.Status);
        views = Child(Assert.Single(explorer.Nodes), "Views");
        Assert.True(views.IsExpanded);
        var shell = Assert.Single(views.Children, node => node.Name == "Shell.cs");
        // The selected file now nests under a file that was never expanded: that file opens so the selection stays in view.
        Assert.True(shell.IsExpanded);
        Assert.True(Assert.Single(shell.Children).IsSelected);

        explorer.ChooseNestingCommand.Execute(FileNestingMode.VisualStudio);
        views = Child(Assert.Single(explorer.Nodes), "Views");
        Assert.True(views.IsExpanded);
        Assert.Equal(["Other.cs", "Shell.cs", "Shell.Tools.cs"], Names(views));
        Assert.True(views.Children[2].IsSelected);
    }

    [Fact]
    public void TheToolbarToggleTurnsNestingOffAndBackToTheModeChosenLast()
    {
        var (explorer, host, _) = Open(FileNestingMode.WithPartialFiles, "Shell.cs", "Shell.Tools.cs");
        var changes = new List<FileNestingMode>();
        explorer.NestingChanged += changes.Add;
        explorer.ToggleNestingCommand.Execute(null);
        Assert.Equal(FileNestingMode.Off, explorer.NestingMode);
        Assert.True(explorer.IsNestingOff);
        Assert.Equal("Related files listed separately in Solution Explorer", host.Status);
        explorer.NestRelatedFiles = true;
        Assert.Equal(FileNestingMode.WithPartialFiles, explorer.NestingMode);
        Assert.True(explorer.IsNestingWithPartialFiles);
        Assert.Equal([FileNestingMode.Off, FileNestingMode.WithPartialFiles], changes);
    }

    [Fact]
    public void TheSavedModeIsAppliedWhenTheFirstTreeIsBuiltUnlessOneWasChosenAlready()
    {
        var host = new Host { WorkspacePath = At("Shop.csproj") };
        var reads = 0;
        // A mode chosen before the first tree is built, as settings.json's "off" is at startup, is not replaced by the saved one.
        var explorer = new SolutionExplorerViewModel(host, [Project("MainWindow.xaml", "MainWindow.xaml.cs")], new FakeDesktop(), new FakeDesktop())
        {
            NestingMode = FileNestingMode.VisualStudio
        };
        var saved = new SolutionExplorerViewModel(host, [Project("MainWindow.xaml", "MainWindow.xaml.cs")], new FakeDesktop(), new FakeDesktop())
        {
            ReadSavedNesting = () => { reads++; return FileNestingMode.Off; }
        };
        var changes = new List<FileNestingMode>();
        saved.NestingChanged += changes.Add;
        saved.Rebuild(keepState: false);
        saved.Rebuild(keepState: true);
        Assert.Equal(1, reads);
        Assert.Equal(FileNestingMode.Off, saved.NestingMode);
        Assert.Empty(changes);
        Assert.Contains(ProjectNode(saved).Children, node => node.Name == "MainWindow.xaml.cs");

        explorer.ReadSavedNesting = () => { reads++; return FileNestingMode.Off; };
        explorer.Rebuild(keepState: false);
        Assert.Equal(1, reads);
        Assert.Equal(FileNestingMode.VisualStudio, explorer.NestingMode);
    }

    [Fact]
    public void RevealingANestedFileOpensTheFilesAboveIt()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Views/MainWindow.xaml", "Views/MainWindow.xaml.cs", "Views/Other.xaml");
        var codeBehind = At("Views", "MainWindow.xaml.cs");
        Assert.True(explorer.Reveal(codeBehind));
        var project = Assert.Single(explorer.Nodes);
        var views = Assert.Single(project.Children, node => node.Name == "Views");
        var window = Assert.Single(views.Children, node => node.Name == "MainWindow.xaml");
        Assert.True(project.IsExpanded && views.IsExpanded && window.IsExpanded);
        Assert.True(Assert.Single(window.Children).IsSelected);
        Assert.False(explorer.Reveal(At("Views", "Missing.xaml.cs")));
    }

    [Fact]
    public void RevealingAFileTheFilterHidesClearsTheFilter()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "MainWindow.xaml", "MainWindow.xaml.cs", "Other.cs");
        explorer.Filter = "Other";
        Assert.True(explorer.Reveal(At("MainWindow.xaml.cs")));
        Assert.False(explorer.IsFiltered);
        Assert.Contains(All(explorer.Nodes), node => node.IsSelected && node.Name == "MainWindow.xaml.cs");
    }

    [Fact]
    public void TheFilterShowsANestedMatchUnderItsParentExpanded()
    {
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "Views/MainWindow.xaml", "Views/MainWindow.xaml.cs", "Views/Other.xaml", "appsettings.json", "appsettings.Development.json");
        explorer.Filter = "xaml.cs";
        var project = Assert.Single(explorer.Nodes);
        Assert.Equal("1 match", project.Detail);
        var views = Assert.Single(project.Children);
        Assert.True(views.IsExpanded);
        var window = Assert.Single(views.Children);
        Assert.Equal("MainWindow.xaml", window.Name);
        Assert.True(window.IsExpanded);
        Assert.Equal("MainWindow.xaml.cs", Assert.Single(window.Children).Name);

        explorer.Filter = "development";
        var settings = Assert.Single(Assert.Single(explorer.Nodes).Children);
        Assert.Equal("appsettings.json", settings.Name);
        Assert.Equal("appsettings.Development.json", Assert.Single(settings.Children).Name);

        explorer.NestingMode = FileNestingMode.Off;
        Assert.Equal("appsettings.Development.json", Assert.Single(Assert.Single(explorer.Nodes).Children).Name);
    }

    [Fact]
    public void AFileTheModelListsAfterARefreshNestsUnderItsParent()
    {
        var (explorer, _, projects) = Open(FileNestingMode.VisualStudio, "Views/MainWindow.xaml", "Views/Other.cs");
        var views = Child(ProjectNode(explorer), "Views");
        Assert.Equal(["MainWindow.xaml", "Other.cs"], Names(views));

        // A file created on disk reaches the tree as the project model's next list of files, and the tree is built again from it.
        projects[0] = Project("Views/MainWindow.xaml", "Views/Other.cs", "Views/MainWindow.xaml.cs");
        explorer.Rebuild(keepState: true);
        views = Child(Assert.Single(explorer.Nodes), "Views");
        Assert.True(views.IsExpanded);
        Assert.Equal(["MainWindow.xaml", "Other.cs"], Names(views));
        Assert.Equal(["MainWindow.xaml.cs"], Names(views.Children[0]));

        projects[0] = Project("Views/Other.cs", "Views/MainWindow.xaml.cs");
        explorer.Rebuild(keepState: true);
        views = Child(Assert.Single(explorer.Nodes), "Views");
        Assert.True(views.IsExpanded);
        Assert.Equal(["MainWindow.xaml.cs", "Other.cs"], Names(views));
    }

    [Fact]
    public void FoldersAreListedOrdinallyWithoutRegardToCase()
    {
        // As files are, and as a folder added through the explorer is placed: an underscore after the letters, whatever
        // the machine's culture would say. SolutionExplorerFileOperationsTests adds _Shared and expects the same order.
        var (explorer, _, _) = Open(FileNestingMode.VisualStudio, "_Shared/Common.cs", "Views/Page.xaml", "models/Order.cs", "b.cs", "A.cs");
        Assert.Equal(["models", "Views", "_Shared", "A.cs", "b.cs", "Shop.csproj"], Names(ProjectNode(explorer)));
    }

    [Fact]
    public void LooseFilesNestAndFollowAChangeOfMode()
    {
        var host = new Host { WorkspacePath = At("Shop.sln") };
        var explorer = new SolutionExplorerViewModel(host, [], new FakeDesktop(), new FakeDesktop()) { NestingMode = FileNestingMode.VisualStudio };
        explorer.ShowFiles(At(), [At("MainWindow.xaml"), At("MainWindow.xaml.cs")]);
        Assert.Equal("MainWindow.xaml.cs", Assert.Single(Assert.Single(explorer.Nodes).Children).Name);
        explorer.NestingMode = FileNestingMode.Off;
        Assert.Equal(["MainWindow.xaml", "MainWindow.xaml.cs"], explorer.Nodes.Select(node => node.Name));
    }

    [Fact]
    public void TheProjectFilesDependentUponNestsWhatTheRulesWouldNot()
    {
        var root = Directory.CreateTempSubdirectory("WpfStudio-Nesting-").FullName;
        try
        {
            var projectPath = Path.Combine(root, "Reports.csproj");
            File.WriteAllText(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Update=\"Sales.cs\"><DependentUpon>Sales.rdlc</DependentUpon></Compile></ItemGroup></Project>");
            var project = new WorkspaceProject("reports", "Reports", projectPath, "net10.0", null, true,
                [new(Path.Combine(root, "Sales.rdlc"), "Sales.rdlc", "None"), new(Path.Combine(root, "Sales.cs"), "Sales.cs", "Compile")]);
            var node = ExplorerNode.ForProject(project, FileNestingMode.VisualStudio);
            node.IsExpanded = true;
            Assert.Equal("Sales.cs", Assert.Single(Assert.Single(node.Children, child => child.Name == "Sales.rdlc").Children).Name);
            node = ExplorerNode.ForProject(project, FileNestingMode.Off);
            node.IsExpanded = true;
            Assert.Contains(node.Children, child => child.Name == "Sales.cs");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void TestsBuildTheirExplorersWithTheNestingTheyWereWrittenAgainst() =>
        Assert.Equal(FileNestingMode.WithPartialFiles, new SolutionExplorerViewModel(new Host(), [], new FakeDesktop(), new FakeDesktop()).NestingMode);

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
