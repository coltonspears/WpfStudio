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

        // All three files can be reached from the folder, each under the file a plan of the whole folder puts it under.
        var views = Find(explorer.Nodes, At("Shop", "Views"))!;
        var shown = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        void Walk(IEnumerable<ExplorerNode> level, string? parent) { foreach (var node in level.Where(node => node.Kind == ExplorerNodeKind.File)) { Assert.True(shown.TryAdd(node.Name, parent), node.Name + " is shown twice"); Walk(node.Children, node.Name); } }
        Walk(views.Children, null);
        Assert.Equal(["Shell.cs", "Shell.Tools.cs", "Shell.Tools.Extra.cs"], shown.Keys.Order(StringComparer.Ordinal));
        var plan = FileNestingRules.Plan(shown.Keys, FileNestingMode.WithPartialFiles, new Dictionary<string, string> { ["Shell.cs"] = "Shell.Tools.Extra.cs" });
        foreach (var (name, parent) in shown) Assert.Equal(plan.ParentOf(name), parent);
        Assert.Equal("Shell.Tools.Extra.cs", shown["Shell.cs"]);

        // A rebuild, with the new file laid over the model as the model was before it, shows the same.
        explorer.Rebuild(keepState: true);
        ExplorerNode.ExpandAll(explorer.Nodes);
        var rebuilt = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        void WalkAgain(IEnumerable<ExplorerNode> level, string? parent) { foreach (var node in level.Where(node => node.Kind == ExplorerNodeKind.File)) { rebuilt[node.Name] = parent; WalkAgain(node.Children, node.Name); } }
        WalkAgain(Find(explorer.Nodes, At("Shop", "Views"))!.Children, null);
        Assert.Equal(shown.OrderBy(file => file.Key, StringComparer.Ordinal), rebuilt.OrderBy(file => file.Key, StringComparer.Ordinal));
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
