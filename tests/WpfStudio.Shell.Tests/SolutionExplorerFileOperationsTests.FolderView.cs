using System.Collections.Concurrent;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;

namespace WpfStudio.Shell.Tests;

/// <summary>The folder on disk in place of the projects.</summary>
public sealed partial class SolutionExplorerFileOperationsTests
{
    private static string[] NamesIn(ExplorerNode node) => [.. node.Children.Select(child => child.Name)];

    [Fact]
    public async Task TheFolderViewShowsWhatIsInNoProjectAndKeepsUpWithTheDisk()
    {
        var (explorer, host) = Open(true, SdkProject, "Order.cs", "Main.xaml", "Main.xaml.cs");
        var readme = Write("# Shop", "README.md");
        Write("on: push", ".github", "workflows", "ci.yml");
        Write("", "Shop", "bin", "Shop.dll");
        Write("", ".git", "config");
        Select(explorer, At("Shop", "Order.cs"));

        explorer.ToggleFolderViewCommand.Execute(null);

        var root = Assert.Single(explorer.Nodes);
        Assert.Equal(_root, root.Path);
        Assert.Equal([".github", "Shop", "README.md", "Shop.sln"], NamesIn(root));
        // The file that was selected still is, in its folder.
        var order = NodeAt(explorer, "Order.cs");
        Assert.Same(order, explorer.SelectedNode);
        var shop = root.Children.Single(node => node.Name == "Shop");
        Assert.Equal(["bin", "Main.xaml", "Order.cs", "Shop.csproj"], NamesIn(shop));
        Assert.True(shop.Children[0].IsFaint);
        Assert.Equal(["Main.xaml.cs"], NamesIn(NodeAt(explorer, "Main.xaml")));
        // What belongs to a project can be renamed, moved and deleted there; the rest can be opened.
        Assert.True(order.IsProjectItem && shop.IsContainer && !shop.IsProjectItem);
        Assert.Null(Find(explorer.Nodes, readme)!.ProjectPath);

        Write("", "Shop", "Price.cs");
        File.Delete(readme);
        explorer.ReadFoldersAgain([At("Shop")]);
        Assert.NotNull(NodeAt(explorer, "Price.cs"));
        Assert.NotNull(Find(explorer.Nodes, readme));
        explorer.ReadFoldersAgain(null);
        Assert.Null(Find(explorer.Nodes, readme));
        Assert.True(NodeAt(explorer, "Order.cs").IsSelected);

        host.Dialogs.Confirmations.Enqueue(true);
        explorer.SelectAlone(NodeAt(explorer, "Price.cs"));
        await explorer.DeleteCommand.ExecuteAsync(null);
        Assert.Equal([At("Shop", "Price.cs")], host.Recycled);

        explorer.CollapseAllCommand.Execute(null);
        Assert.True(root.IsExpanded && !root.Children.Single(node => node.Name == "Shop").IsExpanded);
        explorer.ToggleFolderViewCommand.Execute(null);
        Assert.Equal(ExplorerNodeKind.Solution, Assert.Single(explorer.Nodes).Kind);
    }

    [Fact]
    public async Task TheFilterFindsFilesOfTheWholeFolder()
    {
        var (explorer, _) = Open(true, SdkProject, "Order.cs");
        Write("", "docs", "ordering.md");
        Write("", "Shop", "obj", "ordering.txt");
        explorer.ShowsFolder = true;
        explorer.Filter = "order";
        await UntilAsync(() => Find(explorer.Nodes, At("docs", "ordering.md")) is not null);
        Assert.NotNull(NodeAt(explorer, "Order.cs"));
        Assert.True(NodeAt(explorer, "Order.cs").IsProjectItem);
        // Build output is not searched.
        Assert.Null(Find(explorer.Nodes, At("Shop", "obj", "ordering.txt")));
        Assert.Equal("2 matches", Assert.Single(explorer.Nodes).Detail);
        explorer.Filter = "";
        Assert.Equal(["docs", "Shop", "Shop.sln"], NamesIn(Assert.Single(explorer.Nodes)));
    }

    [Fact]
    public async Task TheWatchReportsEachFolderOnceThingsAreQuiet()
    {
        Directory.CreateDirectory(At("docs"));
        Directory.CreateDirectory(At(".git", "refs"));
        var reports = new ConcurrentQueue<IReadOnlyCollection<string>?>();
        using var watch = new FolderWatch(_root, reports.Enqueue);
        Write("", ".git", "refs", "head");
        for (var number = 0; number < 5; number++) Write("", "docs", $"{number}.md");
        await UntilAsync(() => !reports.IsEmpty);
        Assert.All(reports, report => Assert.Equal([At("docs")], report!));
    }

    [Fact]
    public async Task AnExcludedFileStaysOnDiskAndIsIncludedAgainFromTheFolderView()
    {
        var (explorer, host) = Open(true, SdkProject, "Order.cs", "Main.xaml", "Main.xaml.cs");
        Select(explorer, At("Shop", "Main.xaml"));
        Assert.True(explorer.CanExclude && !explorer.CanInclude);
        await explorer.ExcludeFromProjectCommand.ExecuteAsync(null);

        var text = File.ReadAllText(At("Shop", "Shop.csproj"));
        Assert.Contains("<Page Remove=\"Main.xaml\" />", text, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"Main.xaml.cs\" />", text, StringComparison.Ordinal);
        Assert.True(File.Exists(At("Shop", "Main.xaml")));
        Assert.Null(Find(explorer.Nodes, At("Shop", "Main.xaml")));
        Assert.Equal("Excluded Main.xaml from the project. Nothing was deleted.", host.Changed[^1]);

        // The projects read again, without it.
        _projects[0] = _projects[0] with { Files = [new(At("Shop", "Order.cs"), "Order.cs", "Compile")] };
        explorer.ShowsFolder = true;
        ExplorerNode.ExpandAll(explorer.Nodes);
        Assert.False(NodeAt(explorer, "Order.cs").IsFaint);
        var main = NodeAt(explorer, "Main.xaml");
        Assert.True(main.IsFaint && main.Children.All(child => child.IsFaint));
        explorer.SelectAlone(main);
        Assert.True(explorer.CanInclude && !explorer.CanExclude);
        await explorer.IncludeInProjectCommand.ExecuteAsync(null);
        Assert.Equal(SdkProject, File.ReadAllText(At("Shop", "Shop.csproj")));
        Assert.False(main.IsFaint || main.Children.Any(child => child.IsFaint));
    }

    [Fact]
    public async Task AFolderThatHoldsAProjectStaysWhereItIs()
    {
        var (explorer, host) = Open(true, SdkProject, "Order.cs", "Models/Price.cs");
        explorer.SolutionProjects = [At("Shop", "Shop.csproj"), Write(SdkProject, "Shop", "tests", "Shop.Tests", "Shop.Tests.csproj")];
        explorer.ShowsFolder = true;
        ExplorerNode.ExpandAll(explorer.Nodes);
        var tests = NodeAt(explorer, "tests");
        var models = NodeAt(explorer, "Models");
        explorer.SelectAlone(tests);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.RenameCommand.ExecuteAsync(null));
        Assert.StartsWith("tests holds the project folder Shop.Tests.", failure.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.DeleteCommand.ExecuteAsync(null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.DropCommand.ExecuteAsync(new ExplorerDrop([tests], models, Copy: false)));
        Assert.True(Directory.Exists(At("Shop", "tests", "Shop.Tests")));
        Assert.Empty(host.Recycled);
    }

    [Fact]
    public async Task AFileAddedJustNowStaysAwayOnceExcluded()
    {
        var (explorer, _) = Open(true, SdkProject, "Order.cs");
        Select(explorer, At("Shop", "Order.cs"));
        await explorer.AddItemCommand.ExecuteAsync("Class");
        var form = Assert.IsType<ExplorerNameForm>(explorer.Form);
        form.Name = "Price";
        await form.AcceptCommand.ExecuteAsync(null);
        explorer.SelectAlone(NodeAt(explorer, "Price.cs"));
        await explorer.ExcludeFromProjectCommand.ExecuteAsync(null);
        explorer.Rebuild(keepState: true);
        ExplorerNode.ExpandAll(explorer.Nodes);
        Assert.Null(Find(explorer.Nodes, At("Shop", "Price.cs")));
        Assert.NotNull(Find(explorer.Nodes, At("Shop", "Order.cs")));
    }

    [Fact]
    public async Task AFolderOfAProjectThatListsItsFilesIsIncludedFileByFile()
    {
        var (explorer, host) = Open(false, LegacyProject, "Models/Order.cs");
        Write("", "Shop", "Old", "Deep", "Price.cs");
        Write("", "Shop", "Old", "obj", "Made.cs");
        explorer.ShowsFolder = true;
        ExplorerNode.ExpandAll(explorer.Nodes);
        explorer.SelectAlone(NodeAt(explorer, "Old"));
        await explorer.IncludeInProjectCommand.ExecuteAsync(null);
        var text = File.ReadAllText(At("Shop", "Shop.csproj"));
        Assert.Contains("<Compile Include=\"Old\\Deep\\Price.cs\" />", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Made.cs", text, StringComparison.Ordinal);
        Assert.Equal("Included Old in the project", host.Changed[^1]);
    }

    [Fact]
    public async Task AListThatIsOutOfDateWhenItArrivesIsNotKept()
    {
        var (explorer, host) = Open(true, SdkProject, "Order.cs");
        using var go = new SemaphoreSlim(0);
        var asked = 0;
        explorer.ListFiles = folder =>
        {
            Interlocked.Increment(ref asked);
            go.Wait();
            return [Path.Combine(folder, "order.md")];
        };
        explorer.ShowsFolder = true;
        explorer.Filter = "order";
        await UntilAsync(() => Volatile.Read(ref asked) == 1);
        // Something changes while the first is read: its answer is shown, and the next letter asks again.
        explorer.ReadFoldersAgain(null);
        go.Release();
        await UntilAsync(() => Find(explorer.Nodes, At("order.md")) is not null);
        explorer.Filter = "order.";
        await UntilAsync(() => Volatile.Read(ref asked) == 2);
        // Another folder is opened before that one arrives.
        var other = Directory.CreateDirectory(At("other")).FullName;
        host.WorkspacePath = Write("", "other", "Other.sln");
        explorer.StopWatchingFolder();
        explorer.Rebuild(keepState: false);
        go.Release(2);
        await UntilAsync(() => Find(explorer.Nodes, Path.Combine(other, "order.md")) is not null);
        Assert.Null(Find(explorer.Nodes, At("order.md")));
    }
}
