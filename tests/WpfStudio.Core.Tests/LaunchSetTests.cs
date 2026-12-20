using WpfStudio.Core.Run.LaunchSets;

namespace WpfStudio.Core.Tests;

/// <summary>Launch sets: how entries map to the workspace's projects, what stops a set from starting, the order, and the file they are kept in.</summary>
public sealed class LaunchSetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-LaunchSets-" + Guid.NewGuid().ToString("N"));
    private string Workspace => Path.Combine(_root, "repo");
    private string Project(string name) => Path.Combine(Workspace, "src", name, name + ".csproj");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void EntriesKeepTheirOrderAndNewProjectsAreListedAfterThemAsNone()
    {
        var set = new LaunchSet("Both", [new("src/Client/Client.csproj", LaunchAction.Start, "Client"), new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging)]);

        var items = LaunchSetRules.Resolve(set, Workspace, [Project("Api"), Project("Client"), Project("Worker")]);

        Assert.Equal(["Client", "Api", "Worker"], items.Select(item => item.Name));
        Assert.Equal([LaunchAction.Start, LaunchAction.StartWithoutDebugging, LaunchAction.None], items.Select(item => item.Entry.Action));
        Assert.Equal("Client", items[0].Entry.LaunchProfile);
        Assert.Equal(Project("Client"), items[0].ProjectPath);
        Assert.Equal("src/Worker/Worker.csproj", items[2].Entry.Project);
        Assert.All(items, item => Assert.False(item.IsMissing));
    }

    [Fact]
    public void AProjectThatIsGoneIsKeptButMarkedMissing()
    {
        var set = new LaunchSet("Old", [new("src/Gone/Gone.csproj", LaunchAction.Start), new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging)]);

        var items = LaunchSetRules.Resolve(set, Workspace, [Project("Api")]);

        Assert.Equal(["Gone", "Api"], items.Select(item => item.Name));
        Assert.True(items[0].IsMissing);
        Assert.Equal(LaunchAction.Start, items[0].Entry.Action);
        Assert.False(items[1].IsMissing);
        // Kept as it was, so it comes back when the project does.
        Assert.Equal(set.Entries, LaunchSetRules.ToSet("Old", items).Entries);
        Assert.Contains(LaunchSetRules.Validate(items), problem => problem.StartsWith("Gone is no longer", StringComparison.Ordinal));
        var (started, debugged) = LaunchSetRules.Plan(items, debug: true);
        Assert.Equal(["Api"], started.Select(item => item.Name));
        Assert.Null(debugged);
    }

    [Fact]
    public void BackslashesAndDuplicatesInAHandEditedSetAreTolerated()
    {
        var set = new LaunchSet("Mixed", [new(@"src\Api\Api.csproj", LaunchAction.Start), new("src/Api/Api.csproj", LaunchAction.None), new("")]);

        var item = Assert.Single(LaunchSetRules.Resolve(set, Workspace, [Project("Api")]));

        Assert.Equal(LaunchAction.Start, item.Entry.Action);
        Assert.Equal("src/Api/Api.csproj", item.Entry.Project);
    }

    [Fact]
    public void OnlyOneProjectMayStartWithTheDebuggerAndTheProblemNamesThem()
    {
        var items = LaunchSetRules.Resolve(new("Two", [new("src/Api/Api.csproj", LaunchAction.Start), new("src/Client/Client.csproj", LaunchAction.Start)]),
            Workspace, [Project("Api"), Project("Client")]);

        var problem = Assert.Single(LaunchSetRules.Validate(items));

        Assert.Contains("Only one project can start with the debugger", problem);
        Assert.Contains("Api and Client are set to Start", problem);
        Assert.Empty(LaunchSetRules.Validate(items, debuggerSessions: 2));
    }

    [Fact]
    public void ASetMustStartSomething()
    {
        var items = LaunchSetRules.Resolve(null, Workspace, [Project("Api"), Project("Client")]);

        Assert.All(items, item => Assert.Equal(LaunchAction.None, item.Entry.Action));
        Assert.Equal(["Set at least one project to Start or Start without debugging."], LaunchSetRules.Validate(items));
    }

    [Fact]
    public void DebugStartsTheStartEntryAndRunStartsEveryEntryThatIsNotNoneInOrder()
    {
        var items = LaunchSetRules.Resolve(new("Set", [new("src/Worker/Worker.csproj", LaunchAction.StartWithoutDebugging), new("src/Api/Api.csproj"), new("src/Client/Client.csproj", LaunchAction.Start)]),
            Workspace, [Project("Api"), Project("Client"), Project("Worker")]);

        var run = LaunchSetRules.Plan(items, debug: false);
        var debug = LaunchSetRules.Plan(items, debug: true);

        Assert.Equal(["Worker", "Client"], run.Started.Select(item => item.Name));
        Assert.Null(run.Debugged);
        Assert.Equal(["Worker", "Client"], debug.Started.Select(item => item.Name));
        Assert.Equal("Client", debug.Debugged!.Name);
    }

    [Fact]
    public void MovingStaysInsideTheList()
    {
        List<string> items = ["A", "B", "C"];

        Assert.True(LaunchSetRules.Move(items, 2, -1));
        Assert.Equal(["A", "C", "B"], items);
        Assert.True(LaunchSetRules.Move(items, 0, 1));
        Assert.Equal(["C", "A", "B"], items);
        Assert.False(LaunchSetRules.Move(items, 0, -1));
        Assert.False(LaunchSetRules.Move(items, 2, 1));
        Assert.False(LaunchSetRules.Move(items, 5, -1));
        Assert.Equal(["C", "A", "B"], items);
    }

    [Fact]
    public void AnUnnamedSetIsNamedAfterWhatItStarts()
    {
        var items = LaunchSetRules.Resolve(new("", [new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging), new("src/Client/Client.csproj", LaunchAction.Start)]),
            Workspace, [Project("Api"), Project("Client"), Project("Worker")]);

        Assert.Equal("Api + Client", LaunchSetRules.SuggestName(items));
        Assert.Equal("A, B and C", LaunchSetRules.Join(["A", "B", "C"]));
    }

    [Fact]
    public async Task SetsRoundTripPerWorkspaceWithoutTouchingOtherWorkspaces()
    {
        var store = new LaunchSetStore(Path.Combine(_root, "profile"));
        var other = Path.Combine(_root, "other", "Other.sln");
        var solution = Path.Combine(Workspace, "App.sln");
        var both = new LaunchSet("Api + Client", [new("src/Api/Api.csproj", LaunchAction.StartWithoutDebugging, "https", "net10.0"), new("src/Client/Client.csproj", LaunchAction.Start)]);
        await store.SaveAsync(other, LaunchSetDocument.Empty.SaveAndChoose(new("Other", [new("Other.csproj", LaunchAction.Start)])));

        await store.SaveAsync(solution, LaunchSetDocument.Empty.SaveAndChoose(both).SaveAndChoose(new("Client only", [new("src/Client/Client.csproj", LaunchAction.Start)])).Choose("api + client"));

        var loaded = await new LaunchSetStore(Path.Combine(_root, "profile")).LoadAsync(solution.ToUpperInvariant());
        Assert.Equal(["Api + Client", "Client only"], loaded.Sets.Select(set => set.Name));
        Assert.Equal("Api + Client", loaded.Chosen);
        Assert.Equal(both.Entries, loaded.ChosenSet!.Entries);
        Assert.Equal("Other", (await store.LoadAsync(other)).Chosen);
        Assert.True(File.Exists(Path.Combine(_root, "profile", LaunchSetStore.FileName)));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "profile"), "*.tmp", SearchOption.AllDirectories));
        Assert.Contains("\"StartWithoutDebugging\"", await File.ReadAllTextAsync(store.FilePath));
    }

    [Fact]
    public async Task SavingTheSameNameReplacesTheSetInPlaceAndDeletingTheChosenOneUnchoosesIt()
    {
        var store = new LaunchSetStore(Path.Combine(_root, "profile"));
        var solution = Path.Combine(Workspace, "App.sln");
        var document = LaunchSetDocument.Empty.SaveAndChoose(new("First", [new("a.csproj", LaunchAction.Start)])).SaveAndChoose(new("Second", [new("b.csproj", LaunchAction.Start)]));

        document = document.SaveAndChoose(new("FIRST", [new("c.csproj", LaunchAction.Start)]));
        Assert.Equal(["FIRST", "Second"], document.Sets.Select(set => set.Name));
        Assert.Equal("FIRST", document.Chosen);

        document = document.Delete("first");
        await store.SaveAsync(solution, document);
        var loaded = await store.LoadAsync(solution);
        Assert.Null(loaded.Chosen);
        Assert.Null(loaded.ChosenSet);
        Assert.Equal(["Second"], loaded.Sets.Select(set => set.Name));
    }

    [Fact]
    public async Task AFileThatCannotBeReadLoadsAsNoSetsAndAHandEditIsCleanedUp()
    {
        var store = new LaunchSetStore(Path.Combine(_root, "profile"));
        var solution = Path.Combine(Workspace, "App.sln");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        await File.WriteAllTextAsync(store.FilePath, "{ not json");
        Assert.Same(LaunchSetDocument.Empty, await store.LoadAsync(solution));

        await File.WriteAllTextAsync(store.FilePath, $$"""
            { "Version": 1, "Workspaces": { {{System.Text.Json.JsonSerializer.Serialize(Path.GetFullPath(solution))}}: {
                "Sets": [ { "Name": " Kept ", "Entries": [ { "Project": "a.csproj", "Action": "Start" }, { "Project": "" } ] }, { "Name": "", "Entries": [] }, { "Name": "kept", "Entries": null } ],
                "Chosen": "Nowhere" } } }
            """);
        var loaded = await store.LoadAsync(solution);

        var set = Assert.Single(loaded.Sets);
        Assert.Equal("Kept", set.Name);
        Assert.Equal([new LaunchSetEntry("a.csproj", LaunchAction.Start)], set.Entries);
        Assert.Null(loaded.Chosen);
    }

    [Fact]
    public async Task ConcurrentSavesOfDifferentWorkspacesAreAllKept()
    {
        var store = new LaunchSetStore(Path.Combine(_root, "profile"));
        var solution = Path.Combine(Workspace, "App.sln");

        await Task.WhenAll(Enumerable.Range(0, 8).Select(index => store.SaveAsync(Path.Combine(_root, $"w{index}", "W.sln"), LaunchSetDocument.Empty.SaveAndChoose(new($"Set {index}", [new("a.csproj", LaunchAction.Start)])))));
        await store.SaveAsync(solution, LaunchSetDocument.Empty.SaveAndChoose(new("Mine", [new("a.csproj", LaunchAction.Start)])));

        for (var index = 0; index < 8; index++) Assert.Equal($"Set {index}", (await store.LoadAsync(Path.Combine(_root, $"w{index}", "W.sln"))).Chosen);
        Assert.Equal("Mine", (await store.LoadAsync(solution)).Chosen);
    }
}
