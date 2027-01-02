using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.ComponentModelHost;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Explorer;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Explorer;

/// <summary>
/// What Visual Studio extensions add to Solution Explorer.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ExplorerEntriesTests(UiThread ui)
{
    [Fact]
    public Task EntriesOfAnExtensionStandAboveTheProjects() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();

        var list = host.Solution(EntryPlace.First);
        host.Do("fill");
        var ideas = Assert.Single(list.Entries);

        Assert.True(list.HasEntries);
        Assert.Empty(host.Solution(EntryPlace.Last).Entries);
        Assert.Equal(("ideas", "Folder", "FolderOpen", "About ideas", true), (ideas.Text, ideas.Icon?.Glyph, ideas.OpenIcon?.Glyph, ideas.ToolTip, ideas.IsBold));
        Assert.NotNull(ideas.Below);
        Assert.Equal(["first idea", "second idea"], ideas.Below.Entries.Select(entry => entry.Text));
        Assert.Equal(("Pencil", "Changed"), (ideas.Below.Entries[0].StateIcon?.Glyph, ideas.Below.Entries[0].StateText));
        Assert.Same(ideas, Assert.Single(host.Solution(EntryPlace.First).Entries));
        Assert.Empty(host.Running.Troubles);
    });

    [Fact]
    public Task EntriesFollowWhatTheExtensionChanges() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        host.Do("fill");
        var ideas = Assert.Single(host.Solution(EntryPlace.First).Entries);
        var changes = new List<string?>();
        ideas.PropertyChanged += (_, change) => changes.Add(change.PropertyName);
        var below = ideas.Below ?? throw new InvalidOperationException("Nothing is below it.");
        _ = below.Entries;
        below.PropertyChanged += (_, change) => changes.Add(change.PropertyName);

        host.Do("rename");
        host.Do("add");
        await WaitForAsync(() => changes.Count >= 3);

        Assert.Equal("plans", ideas.Text);
        Assert.Equal(3, below.Entries.Count);
        Assert.Contains(nameof(IEntryList.Entries), changes);
    });

    [Fact]
    public Task EntryOpensAndHasItsOwnMenu() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        host.Do("fill");
        var idea = Assert.Single(host.Solution(EntryPlace.First).Entries).Below?.Entries[0] ?? throw new InvalidOperationException("Nothing is below it.");

        Assert.True(idea.CanOpenOnClick);
        Assert.True(idea.Open(EntryOpening.Click));
        Assert.True(idea.Open(EntryOpening.DoubleClick));
        Assert.True(idea.ShowMenu(new ScreenPoint(30, 40)));
        await idea.RefreshAsync();

        Assert.Equal("open first idea True|open first idea False|refresh first idea", host.Do(""));
        Assert.Contains("menu 12121212-2222-3333-4444-555555555555:7 30,40", host.Running.Ide.Calls);
    });

    [Fact]
    public Task EntryIsDraggedOntoAnother() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        host.Do("fill");
        var ideas = Assert.Single(host.Solution(EntryPlace.First).Entries);
        var idea = ideas.Below?.Entries[0] ?? throw new InvalidOperationException("Nothing is below it.");
        var drag = NewDrag("a note");

        Assert.Equal((true, false), (idea.CanBeDragged, idea.CanTakeDrops));
        Assert.Equal((false, true), (ideas.CanBeDragged, ideas.CanTakeDrops));
        Assert.True(idea.StartDrag());
        ideas.Drag(EntryDragStep.Enter, drag);
        ideas.Drag(EntryDragStep.Over, drag);
        ideas.Drag(EntryDragStep.Leave, drag);
        ideas.Drag(EntryDragStep.Drop, drag);

        Assert.Equal(DragDropEffects.Move, drag.Effects);
        Assert.Equal("drag first idea|enter ideas|leave ideas|drop a note On ideas", host.Do(""));
    });

    [Fact]
    public Task SearchGivesTheWayToWhatItFinds() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        _ = host.Solution(EntryPlace.First).HasEntries;
        host.Do("fill");

        var found = Assert.Single(await host.Entries.FindAsync("second"));

        Assert.Equal(ExplorerItemKind.Solution, found.Place.Kind);
        Assert.Equal(["ideas", "second idea"], found.Steps.Select(entry => entry.Text));
        Assert.Empty(await host.Entries.FindAsync("nowhere"));
    });

    [Fact]
    public Task ExtensionTakesPartOnlyWhileItsStateIsReached() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var news = 0;
        host.Running.Messenger.Register<ExplorerEntriesTests, ExplorerEntriesChangedMessage>(this, (_, _) => news++);
        var project = host.Running.Workspace.PathOf("App", "App.csproj");
        var list = host.Entries.EntriesBelow(new ExplorerItem(ExplorerItemKind.Project, project, project)).Single(list => list.Place == EntryPlace.Last);

        Assert.False(list.HasEntries);

        host.Running.Messenger.Send(new IdeStateChangedMessage(new IdeState { Solution = host.Running.Workspace.PathOf("Sample.sln"), IsDebugging = true }));

        Assert.Equal("of App", Assert.Single(list.Entries).Text);
        Assert.True(news > 0);
    });

    [Fact]
    public Task SolutionWithoutSuchAnExtensionHasNoLists() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");

        Assert.Empty(host.Get<IExplorerEntries>().EntriesBelow(new ExplorerItem(ExplorerItemKind.Solution, host.Workspace.PathOf("Sample.sln"))));
        Assert.False(host.Get<WpfStudio.Extensions.Host.Composition.ExtensionComposition>().Exports(typeof(Microsoft.VisualStudio.Shell.IAttachedCollectionSourceProvider)));
    });

    private static async Task<TreeHost> StartAsync()
    {
        var running = await RunningHost.StartAsync();
        var entries = running.Get<IExplorerEntries>();
        await running.InstallAsync("SampleTree.vsix", SampleExtension.WriteTree);
        running.Workspace.Show("A.cs");
        await WaitForAsync(() => running.Get<ITreeProviders>().Searches.Count > 0);

        return new TreeHost(running, entries);
    }

    // WPF makes these only while something is dragged with the mouse.
    private static DragEventArgs NewDrag(string content)
    {
        var made = Activator.CreateInstance(
            typeof(DragEventArgs),
            BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            [new DataObject(content), DragDropKeyStates.None, DragDropEffects.All, new Border(), default(Point)],
            culture: null);

        return Assert.IsType<DragEventArgs>(made);
    }

    private static async Task WaitForAsync(Func<bool> isDone)
    {
        for (var turn = 0; turn < 400 && !isDone(); turn++)
        {
            await Task.Delay(20);
        }

        Assert.True(isDone());
    }

    // A host with the sample that fills the tree.
    private sealed record TreeHost(RunningHost Running, IExplorerEntries Entries) : IAsyncDisposable
    {
        public IEntryList Solution(EntryPlace place) => Entries.EntriesBelow(new ExplorerItem(ExplorerItemKind.Solution, Running.Workspace.PathOf("Sample.sln"))).Single(list => list.Place == place);

        public string Do(string what) => Running.Service<SComponentModel, IComponentModel>().GetExtensions<Func<string, string>>().Single()(what);

        public ValueTask DisposeAsync() => Running.DisposeAsync();
    }
}
