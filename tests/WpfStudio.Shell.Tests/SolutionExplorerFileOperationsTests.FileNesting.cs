using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The file commands on nested files. A XAML file's code-behind and a resource file's Designer file go wherever their
/// parent goes, as they did before nesting had modes; other nested files, such as appsettings.Development.json, are
/// files of their own that stay when their parent is deleted.
/// </summary>
public sealed partial class SolutionExplorerFileOperationsTests
{
    private (SolutionExplorerViewModel Explorer, FileHost Host) OpenNested(params string[] files)
    {
        var (explorer, host) = Open(true, SdkProject, files);
        explorer.NestingMode = FileNestingMode.VisualStudio;
        ExplorerNode.ExpandAll(explorer.Nodes);
        return (explorer, host);
    }

    /// <summary>
    /// The files of a folder or project as the tree lists them, nested files indented two spaces a level. The node is
    /// expanded first, as a click does: until then a folder holds only "Loading…", and expanding builds its children at
    /// once, on this thread.
    /// </summary>
    private static string[] Outline(ExplorerNode folder)
    {
        folder.IsExpanded = true;
        Assert.True(folder.HasLoadedChildren, folder.Name + " still shows Loading…");
        var lines = new List<string>();
        void Visit(IEnumerable<ExplorerNode> level, int depth)
        {
            foreach (var node in level.Where(node => node.Kind == ExplorerNodeKind.File))
            {
                lines.Add(new string(' ', depth * 2) + node.Name);
                Visit(node.Children, depth + 1);
            }
        }
        Visit(folder.Children, 0);
        return [.. lines];
    }

    /// <summary>The node <paramref name="path"/> is nested under, or null when it is not nested under a file.</summary>
    private static ExplorerNode? NestedUnder(IEnumerable<ExplorerNode> nodes, string path)
    {
        foreach (var node in nodes)
        {
            if (node.Kind == ExplorerNodeKind.File && node.Children.Any(child => child.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return node;
            if (NestedUnder(node.Children, path) is { } found) return found;
        }
        return null;
    }

    [Fact]
    public async Task AFileAddedBesideItsParentNestsUnderItAtOnceAndAParentAddedTakesItsFilesIn()
    {
        var (explorer, _) = OpenNested("Views/Page.xaml", "Views/Other.xaml.cs");
        Assert.Null(NestedUnder(explorer.Nodes, At("Shop", "Views", "Other.xaml.cs")));

        Select(explorer, At("Shop", "Views"));
        await explorer.AddItemCommand.ExecuteAsync("File");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Page.xaml.cs";
        await form.AcceptCommand.ExecuteAsync(null);
        var page = NestedUnder(explorer.Nodes, At("Shop", "Views", "Page.xaml.cs"));
        Assert.Equal(At("Shop", "Views", "Page.xaml"), page?.Path);
        // Selected, with the file it nests under opened to show it.
        Assert.True(page!.IsExpanded);
        Assert.True(Assert.Single(page.Children).IsSelected);

        Select(explorer, At("Shop", "Views"));
        await explorer.AddItemCommand.ExecuteAsync("File");
        form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Other.xaml";
        await form.AcceptCommand.ExecuteAsync(null);
        Assert.Equal(At("Shop", "Views", "Other.xaml"), NestedUnder(explorer.Nodes, At("Shop", "Views", "Other.xaml.cs"))?.Path);
        var views = Find(explorer.Nodes, At("Shop", "Views"))!;
        Assert.Equal(["Other.xaml", "Page.xaml"], views.Children.Select(node => node.Name));
    }

    [Fact]
    public async Task AFileAddedBetweenTwoThatTheProjectFileTiedTheOtherWayLeavesTheFolderAsARebuildShowsIt()
    {
        // The project puts Shell.cs under Shell.Tools.Extra.cs, against the partial-file rule, which gives way.
        const string project = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <Compile Update=\"Views\\Shell.cs\">\n      <DependentUpon>Shell.Tools.Extra.cs</DependentUpon>\n    </Compile>\n  </ItemGroup>\n</Project>\n";
        var (explorer, _) = Open(true, project, "Views/Shell.cs", "Views/Shell.Tools.Extra.cs");
        explorer.NestingMode = FileNestingMode.WithPartialFiles;
        ExplorerNode.ExpandAll(explorer.Nodes);
        Assert.Equal(At("Shop", "Views", "Shell.Tools.Extra.cs"), NestedUnder(explorer.Nodes, At("Shop", "Views", "Shell.cs"))?.Path);

        Select(explorer, At("Shop", "Views"));
        await explorer.AddItemCommand.ExecuteAsync("File");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Shell.Tools.cs";
        await form.AcceptCommand.ExecuteAsync(null);

        // Each file once, under the file a plan of the whole folder puts it under, siblings in the tree's own order. The
        // cycle loses the partial-file link of Shell.Tools.cs, the first by name of the two links it may lose.
        var views = Find(explorer.Nodes, At("Shop", "Views"))!;
        Assert.Equal(["Shell.Tools.cs", "  Shell.Tools.Extra.cs", "    Shell.cs"], Outline(views));
        var plan = FileNestingRules.Plan(["Shell.cs", "Shell.Tools.cs", "Shell.Tools.Extra.cs"], FileNestingMode.WithPartialFiles, new Dictionary<string, string> { ["Shell.cs"] = "Shell.Tools.Extra.cs" });
        Assert.Equal("Shell.Tools.Extra.cs", plan.ParentOf("Shell.cs"));
        Assert.Equal("Shell.Tools.cs", plan.ParentOf("Shell.Tools.Extra.cs"));
        Assert.Null(plan.ParentOf("Shell.Tools.cs"));

        // A rebuild, with the new file laid over the model as the model was before it, shows the same, in the same order.
        explorer.Rebuild(keepState: true);
        Assert.Equal(["Shell.Tools.cs", "  Shell.Tools.Extra.cs", "    Shell.cs"], Outline(Find(explorer.Nodes, At("Shop", "Views"))!));
    }

    [Fact]
    public async Task AFileAddedToAFolderNeverExpandedNestsWhenTheFolderIsBuilt()
    {
        var (explorer, _) = OpenNested("Views/Page.xaml", "Views/Other.cs");
        // The tree as it first appears: the project open, its folders not yet built.
        explorer.Rebuild(keepState: false);
        var project = Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Kind == ExplorerNodeKind.Project);
        project.IsExpanded = true;
        var views = Assert.Single(project.Children, node => node.Name == "Views");
        Assert.False(views.HasLoadedChildren);

        explorer.SelectedNode = views;
        await explorer.AddItemCommand.ExecuteAsync("File");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Page.xaml.cs";
        await form.AcceptCommand.ExecuteAsync(null);

        // Selecting the new file built the folder, and the file went under its XAML, once.
        Assert.True(views.IsExpanded);
        Assert.Equal(["Other.cs", "Page.xaml", "  Page.xaml.cs"], Outline(views));
        var page = Assert.Single(views.Children, node => node.Name == "Page.xaml");
        Assert.True(page.IsExpanded);
        Assert.True(Assert.Single(page.Children).IsSelected);
    }

    [Fact]
    public async Task AFolderAddedThroughTheExplorerStandsWhereTheModelsTreeListsIt()
    {
        // Folders and files are both listed ordinally without regard to case, whatever the machine's culture: an
        // underscore comes after the letters, where a culture's order would put it first.
        var (explorer, _) = OpenNested("Views/Page.xaml", "Models/Order.cs");
        explorer.SelectedNode = Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Kind == ExplorerNodeKind.Project);
        await explorer.AddItemCommand.ExecuteAsync("Folder");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "_Shared";
        await form.AcceptCommand.ExecuteAsync(null);
        string[] FolderNames() => [.. Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Kind == ExplorerNodeKind.Project).Children.Where(node => node.Kind == ExplorerNodeKind.Folder).Select(node => node.Name)];
        Assert.Equal(["Models", "Views", "_Shared"], FolderNames());

        // FileNestingExplorerTests.FoldersAreListedOrdinallyWithoutRegardToCase builds the same folders from the model.
        explorer.Rebuild(keepState: true);
        Assert.Equal(["Models", "Views", "_Shared"], FolderNames());
    }

    [Fact]
    public async Task AFileAddedUnderACollapsedParentJoinsItsNestedFilesInOrderAndOpensIt()
    {
        var (explorer, _) = OpenNested("appsettings.json", "appsettings.Development.json");
        var project = Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Kind == ExplorerNodeKind.Project);
        var settings = Assert.Single(project.Children, node => node.Name == "appsettings.json");
        settings.IsExpanded = false;

        explorer.SelectedNode = project;
        await explorer.AddItemCommand.ExecuteAsync("File");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "appsettings.Production.json";
        await form.AcceptCommand.ExecuteAsync(null);

        Assert.True(settings.IsExpanded);
        Assert.Equal(["appsettings.Development.json", "appsettings.Production.json"], settings.Children.Select(node => node.Name));
        Assert.True(settings.Children[1].IsSelected);
        Assert.Equal(["appsettings.json", "  appsettings.Development.json", "  appsettings.Production.json", "Shop.csproj"], Outline(project));
    }

    [Fact]
    public async Task DeletingAXamlFileTakesItsCodeBehindAndLeavesOtherNestedFilesInTheFolder()
    {
        var (explorer, host) = OpenNested("Views/Page.xaml", "Views/Page.xaml.cs", "appsettings.json", "appsettings.Development.json");
        Assert.Equal(At("Shop", "appsettings.json"), NestedUnder(explorer.Nodes, At("Shop", "appsettings.Development.json"))?.Path);

        Select(explorer, At("Shop", "Views", "Page.xaml"));
        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.DeleteCommand.ExecuteAsync(null);
        Assert.StartsWith("Delete Page.xaml and Page.xaml.cs?", host.Dialogs.Confirmed[^1].Message, StringComparison.Ordinal);
        Assert.False(File.Exists(At("Shop", "Views", "Page.xaml.cs")));
        Assert.Null(Find(explorer.Nodes, At("Shop", "Views", "Page.xaml")));
        Assert.Null(Find(explorer.Nodes, At("Shop", "Views", "Page.xaml.cs")));

        Select(explorer, At("Shop", "appsettings.json"));
        host.Dialogs.Confirmations.Enqueue(true);
        await explorer.DeleteCommand.ExecuteAsync(null);
        Assert.StartsWith("Delete appsettings.json?", host.Dialogs.Confirmed[^1].Message, StringComparison.Ordinal);
        Assert.True(File.Exists(At("Shop", "appsettings.Development.json")));
        // Still in the tree, now in the project's folder itself rather than under the deleted file.
        var development = Find(explorer.Nodes, At("Shop", "appsettings.Development.json"));
        Assert.NotNull(development);
        Assert.Null(NestedUnder(explorer.Nodes, At("Shop", "appsettings.Development.json")));
        Assert.Contains(development, Assert.Single(Assert.Single(explorer.Nodes).Children, node => node.Kind == ExplorerNodeKind.Project).Children);
    }

    [Fact]
    public async Task RenamingAXamlFileRenamesItsCodeBehindAndTheTreeShowsThemNestedUnderTheNewName()
    {
        var (explorer, host) = OpenNested("Views/Page.xaml", "Views/Page.xaml.cs");
        Select(explorer, At("Shop", "Views", "Page.xaml"));
        await explorer.RenameCommand.ExecuteAsync(null);
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Home.xaml";
        await form.AcceptCommand.ExecuteAsync(null);

        Assert.True(File.Exists(At("Shop", "Views", "Home.xaml.cs")));
        Assert.Contains(new FileMove(At("Shop", "Views", "Page.xaml.cs"), At("Shop", "Views", "Home.xaml.cs"), false), host.Followed);
        Assert.Equal(At("Shop", "Views", "Home.xaml"), NestedUnder(explorer.Nodes, At("Shop", "Views", "Home.xaml.cs"))?.Path);
        Assert.Null(Find(explorer.Nodes, At("Shop", "Views", "Page.xaml.cs")));

        // A rebuild from the model as it was before the refresh still shows the pair under the new name.
        explorer.Rebuild(keepState: true);
        ExplorerNode.ExpandAll(explorer.Nodes);
        Assert.Equal(At("Shop", "Views", "Home.xaml"), NestedUnder(explorer.Nodes, At("Shop", "Views", "Home.xaml.cs"))?.Path);
        Assert.Null(Find(explorer.Nodes, At("Shop", "Views", "Page.xaml")));
        Assert.Null(Find(explorer.Nodes, At("Shop", "Views", "Page.xaml.cs")));
    }

    [Fact]
    public async Task MovingAXamlFileTakesItsCodeBehindAndTheyArriveNested()
    {
        var (explorer, _) = OpenNested("Views/Page.xaml", "Views/Page.xaml.cs", "Models/Order.cs");
        var page = Find(explorer.Nodes, At("Shop", "Views", "Page.xaml"))!;
        await explorer.DropCommand.ExecuteAsync(new ExplorerDrop([page], Find(explorer.Nodes, At("Shop", "Models"))!, false));

        Assert.True(File.Exists(At("Shop", "Models", "Page.xaml.cs")));
        Assert.False(File.Exists(At("Shop", "Views", "Page.xaml.cs")));
        Assert.Equal(At("Shop", "Models", "Page.xaml"), NestedUnder(explorer.Nodes, At("Shop", "Models", "Page.xaml.cs"))?.Path);
        Assert.Null(Find(explorer.Nodes, At("Shop", "Views", "Page.xaml.cs")));
    }
}
