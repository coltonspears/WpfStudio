using System.Collections;
using System.Windows.Data;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions.Explorer;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The rows that extensions add to Solution Explorer.
/// </summary>
public sealed class AddedEntriesTests
{
    private static readonly string s_root = Path.Combine(Path.GetTempPath(), "Shop");

    [Fact]
    public Task EntriesStandAroundTheProjectsAndAreMadeWhenTheSolutionOpens() => RunAsync((context, entries, added) =>
    {
        entries.Solution.Entries = [new SampleEntry("files")];
        var solution = context.Shell.Explorer.Nodes.Single();
        solution.IsExpanded = false;

        var closed = NamesOf(added.RowsOf(solution));
        solution.IsExpanded = true;
        added.Open(solution);

        Assert.Equal(["Loading…", "Shop", "Store"], closed);
        Assert.Equal(["files", "Shop", "Store"], NamesOf(added.RowsOf(solution)));
        Assert.Same(added.RowsOf(solution), added.RowsOf(solution));

        return Task.CompletedTask;
    });

    [Fact]
    public Task NodeWithoutEntriesShowsItsOwnChildren() => RunAsync((context, entries, added) =>
    {
        var project = context.Shell.Explorer.Nodes.Single().Children[0];

        Assert.Same(project.Children, added.RowsOf(project));

        entries.ProjectPath = project.Path;
        entries.Project.Entries = [new SampleEntry("package")];
        project.IsExpanded = true;

        Assert.Equal(["A.cs", "package"], NamesOf(added.RowsOf(project)));

        return Task.CompletedTask;
    });

    [Fact]
    public Task RowsFollowTheEntriesAndKeepTheirPlace() => RunAsync((context, entries, added) =>
    {
        var (one, two, three) = (new SampleEntry("1", new SampleEntry("1a")), new SampleEntry("2"), new SampleEntry("3"));
        entries.Solution.Entries = [one, two];
        var solution = context.Shell.Explorer.Nodes.Single();
        solution.IsExpanded = true;
        var rows = added.RowsOf(solution);
        var first = RowsIn(rows).OfType<EntryRow>().First();
        first.IsExpanded = true;

        entries.Solution.Entries = [three, two, one];

        Assert.Equal(["3", "2", "1", "Shop", "Store"], NamesOf(rows));
        Assert.Same(first, RowsIn(rows).OfType<EntryRow>().Last());
        Assert.True(first.IsExpanded);
        Assert.Equal("1a", first.Children.Single().ToString());

        entries.Solution.Entries = [];

        Assert.Equal(["Shop", "Store"], NamesOf(rows));

        return Task.CompletedTask;
    });

    [Fact]
    public Task DoubleClickOpensAFileAndTogglesAFolder() => RunAsync((context, _, _) =>
    {
        var workshop = new RowWorkshop(context.Services.GetRequiredService<IMessenger>());
        var file = new SampleEntry("a.txt") { IsFile = true };
        var folder = new SampleEntry("docs", file);
        var (fileRow, folderRow) = (workshop.RowOf(file), workshop.RowOf(folder));

        fileRow.Activate(EntryOpening.DoubleClick);
        folderRow.Activate(EntryOpening.Key);
        folderRow.Activate(EntryOpening.Key);
        fileRow.Preview();
        folderRow.Preview();

        Assert.Equal(["open DoubleClick", "open Click"], file.Calls);
        Assert.Equal(["open Key"], folder.Calls);
        Assert.False(folderRow.IsExpanded);

        return Task.CompletedTask;
    });

    [Fact]
    public Task EntryThatFailsIsNamedAndTheTreeStays() => RunAsync(async (context, entries, added) =>
    {
        var troubles = new List<ExtensionTroubleMessage>();
        context.Services.GetRequiredService<IMessenger>().Register<ExtensionTroubleMessage>(troubles, (_, message) => troubles.Add(message));
        var broken = new SampleEntry("a") { IsFile = true };
        entries.Solution.Entries = [broken];
        var solution = context.Shell.Explorer.Nodes.Single();
        solution.IsExpanded = true;
        var row = RowsIn(added.RowsOf(solution)).OfType<EntryRow>().Single();
        broken.Error = new InvalidOperationException("No.");

        row.Activate(EntryOpening.DoubleClick);
        await added.RefreshAsync();
        entries.Error = broken.Error;
        var rows = added.RowsOf(solution);
        var hasFound = await added.SearchAsync("a");

        Assert.Same(solution.Children, rows);
        Assert.False(hasFound);
        Assert.Equal(4, troubles.Count);
        Assert.All(troubles, trouble => Assert.Equal("WpfStudio.Shell.Tests", trouble.Owner));
    });

    [Fact]
    public Task SearchShowsWhatWasFoundBelowItsProject() => RunAsync(async (context, entries, added) =>
    {
        var explorer = context.Shell.Explorer;
        var store = explorer.Nodes.Single().Children[1];
        var (root, folder, first, second) = (new SampleEntry("root"), new SampleEntry("docs"), new SampleEntry("plan.md") { IsFile = true }, new SampleEntry("plans.md") { IsFile = true });
        entries.Found =
        [
            new FoundEntry(new ExplorerItem(ExplorerItemKind.Project, store.Path, store.Path), [root, folder, first]),
            new FoundEntry(new ExplorerItem(ExplorerItemKind.Project, store.Path, store.Path), [root, folder, second])
        ];

        explorer.Filter = "plan";
        await WaitForAsync(() => explorer.Nodes.Count > 0);

        var project = explorer.Nodes.Single().Children.Single();
        Assert.Equal("Store", project.Name);
        Assert.True(project.IsExpanded);
        var top = Assert.Single(RowsIn(added.RowsOf(project)).OfType<EntryRow>());
        var below = Assert.IsType<EntryRow>(Assert.Single(top.Children));
        Assert.Equal(["plan.md", "plans.md"], below.Children.Select(row => row.ToString()));
        Assert.True(top.IsExpanded && below.IsExpanded);

        explorer.Filter = "";

        Assert.Equal(2, explorer.Nodes.Single().Children.Count);
        Assert.False(added.HasFoundIn(project.Path));
    });

    [Fact]
    public Task ClickOnAnEntryShowsItWhereTheUserWantsThatForFiles() => RunAsync(async (context, _, _) =>
    {
        var file = new SampleEntry("a.txt") { IsFile = true };
        var row = new RowWorkshop(context.Services.GetRequiredService<IMessenger>()).RowOf(file);

        await context.Shell.PreviewNodeCommand.ExecuteAsync(row);
        context.Shell.Editor.PreviewOnClick = true;
        await context.Shell.PreviewNodeCommand.ExecuteAsync(row);

        Assert.True(context.Shell.PreviewNodeCommand.CanExecute(row));
        Assert.Equal(["open Click"], file.Calls);
    });

    [Fact]
    public Task TreeAsksAgainWhenAnExtensionHasOtherEntries() => RunAsync((context, entries, added) =>
    {
        var before = added.Generation;

        context.Services.GetRequiredService<IMessenger>().Send(new ExplorerEntriesChangedMessage());

        Assert.NotEqual(before, added.Generation);

        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("a.cs", false, 0, "CSharp", "")]
    [InlineData(null, false, 2, "Folder", "")]
    [InlineData(null, true, 0, "File", "")]
    public void PictureFitsTheEntry(string? file, bool isOpen, int below, string expected, string glyph)
    {
        var icon = file is null ? null : new Extensibility.Contributions.ContributedIcon { FileName = file };

        var picture = Assert.IsType<RowPicture>(RowPictureConverter.Instance.Convert([icon, icon, isOpen, below], typeof(object), null, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal((expected, glyph), (picture.File, picture.Glyph));
    }

    private static Task RunAsync(Func<ShellTestContext, SampleEntries, AddedEntries, Task> test) => ShellTestContext.OnUiThreadAsync(async context =>
    {
        var entries = new SampleEntries();
        var added = new AddedEntries(context.Shell, new Lazy<IEnumerable<IExplorerEntries>>([entries]), context.Services.GetRequiredService<IMessenger>());
        context.Shell.Workspace = new WorkspaceSnapshot(Path.Combine(s_root, "Shop.sln"), "10.0.100", [Project("Shop", "A.cs"), Project("Store", "B.cs")], []);
        foreach (var project in context.Shell.Workspace.Projects)
        {
            context.Shell.Projects.Add(project);
        }

        context.Shell.Explorer.Rebuild(keepState: false);
        added.Begin();

        await test(context, entries, added);
    });

    private static WorkspaceProject Project(string name, string file) => new(name, name, Path.Combine(s_root, name, name + ".csproj"), "net10.0", null, true, [new WorkspaceFile(Path.Combine(s_root, name, file), file, "Compile")]);

    private static IReadOnlyList<object> RowsIn(IEnumerable rows) => rows is CompositeCollection all
        ? [.. all.OfType<CollectionContainer>().SelectMany(part => part.Collection.Cast<object>())]
        : [.. rows.Cast<object>()];

    private static IReadOnlyList<string> NamesOf(IEnumerable rows) => [.. RowsIn(rows).Select(row => (row as ExplorerNode)?.Name ?? row.ToString() ?? "").Where(name => name is not ("Dependencies" or "Shop.csproj" or "Store.csproj"))];

    private static async Task WaitForAsync(Func<bool> isDone)
    {
        for (var turn = 0; turn < 200 && !isDone(); turn++)
        {
            await Task.Delay(25);
        }

        Assert.True(isDone());
    }
}
