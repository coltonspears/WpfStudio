using WpfStudio.Core.Session;

namespace WpfStudio.Core.Tests;

/// <summary>Reopening a workspace's tabs: the saved sessions, which tabs come back, where carets go, and the branch a workspace is on.</summary>
public sealed class SessionRestoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-SessionTests-" + Guid.NewGuid().ToString("N"));
    public SessionRestoreTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch (IOException) { } }

    private string Workspace => Path.Combine(_root, "App", "App.sln");
    private static SessionTab Tab(string name, long lastActive = 0, bool active = false, bool pinned = false) =>
        new(Path.Combine("C:", "src", name), LastActive: lastActive, IsActive: active, IsPinned: pinned);

    [Fact]
    public async Task ASessionIsKeptPerWorkspaceAndBranchAndReadBackAsWritten()
    {
        var store = new SessionStore(_root);
        var main = new SessionRecord(Workspace, "main", DateTimeOffset.UnixEpoch, [Tab("A.cs") with { CaretLine = 12, CaretColumn = 5, VerticalOffset = 340.5 }, Tab("B.xaml", active: true, pinned: true)]);
        await store.SaveAsync(main);
        await store.SaveAsync(main with { Branch = null, Tabs = [Tab("C.cs")] });

        var read = await store.LoadAsync(Workspace, "main");
        Assert.NotNull(read);
        Assert.Equal(main.Tabs, read.Tabs);
        Assert.Equal("C.cs", Path.GetFileName(Assert.Single((await store.LoadAsync(Workspace, null))!.Tabs).Path));
        Assert.Null(await store.LoadAsync(Workspace, "Main"));
        Assert.Null(await store.LoadAsync(Path.Combine(_root, "Other.sln"), "main"));
        // The same workspace named with a different case is the same workspace, as on Windows.
        Assert.NotNull(await store.LoadAsync(Workspace.ToUpperInvariant(), "main"));
    }

    [Fact]
    public async Task TheLatestSaveWinsAndNoTemporaryFileIsLeft()
    {
        var store = new SessionStore(_root);
        var saves = Enumerable.Range(1, 30).Select(i => store.SaveAsync(new(Workspace, "main", DateTimeOffset.UnixEpoch, [Tab(i + ".cs")]))).ToArray();
        store.Save(new(Workspace, "main", DateTimeOffset.UnixEpoch, [Tab("last.cs")]));
        await Task.WhenAll(saves);

        Assert.Equal("last.cs", Path.GetFileName(Assert.Single((await store.LoadAsync(Workspace, "main"))!.Tabs).Path));
        Assert.Equal([".json"], Directory.GetFiles(store.Directory).Select(Path.GetExtension).Distinct());
    }

    [Fact]
    public async Task AnUnreadableSessionIsNoSession()
    {
        var store = new SessionStore(_root);
        Directory.CreateDirectory(store.Directory);
        await File.WriteAllTextAsync(store.PathFor(Workspace, "main"), "{ not json");
        Assert.Null(await store.LoadAsync(Workspace, "main"));
    }

    [Fact]
    public async Task ForgettingAWorkspaceDeletesItsSessionsOnEveryBranchAndNoOther()
    {
        var store = new SessionStore(_root);
        var other = Path.Combine(_root, "Other", "Other.sln");
        await store.SaveAsync(new(Workspace, "main", DateTimeOffset.UnixEpoch, [Tab("A.cs")]));
        await store.SaveAsync(new(Workspace, null, DateTimeOffset.UnixEpoch, [Tab("A.cs")]));
        await store.SaveAsync(new(other, "main", DateTimeOffset.UnixEpoch, [Tab("A.cs")]));

        Assert.Equal(2, store.Forget(Workspace));

        Assert.Null(await store.LoadAsync(Workspace, "main"));
        Assert.Null(await store.LoadAsync(Workspace, null));
        Assert.NotNull(await store.LoadAsync(other, "main"));
    }

    [Fact]
    public async Task SessionsOfWorkspacesNotOpenedFor90DaysArePruned()
    {
        var store = new SessionStore(_root);
        var now = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
        var old = Path.Combine(_root, "Old.sln");
        await store.SaveAsync(new(Workspace, "main", DateTimeOffset.UnixEpoch, [Tab("A.cs")]));
        await store.SaveAsync(new(old, "main", DateTimeOffset.UnixEpoch, [Tab("A.cs")]));
        File.SetLastWriteTimeUtc(store.PathFor(Workspace, "main"), now.AddDays(-89));
        File.SetLastWriteTimeUtc(store.PathFor(old, "main"), now.AddDays(-91));

        Assert.Equal(1, store.Prune(now, TimeSpan.FromDays(90)));

        Assert.NotNull(await store.LoadAsync(Workspace, "main"));
        Assert.Null(await store.LoadAsync(old, "main"));
    }

    [Fact]
    public void AtMost40TabsAreKeptTheActivePinnedAndMostRecentlyUsedOnesInTheirOrder()
    {
        var tabs = Enumerable.Range(0, 45).Select(i => Tab(i + ".cs", lastActive: 100 + i)).ToList();
        tabs[0] = tabs[0] with { IsActive = true };
        tabs[1] = tabs[1] with { IsPinned = true };

        var kept = SessionPlanner.Trim(tabs);

        Assert.Equal(40, kept.Count);
        Assert.Equal(["0.cs", "1.cs", "7.cs"], kept.Take(3).Select(tab => Path.GetFileName(tab.Path)));
        Assert.Equal("44.cs", Path.GetFileName(kept[^1].Path));
        Assert.Equal(kept.OrderBy(tab => int.Parse(Path.GetFileNameWithoutExtension(tab.Path), System.Globalization.CultureInfo.InvariantCulture)), kept);
    }

    [Fact]
    public async Task ASavedSessionKeepsAtMost40Tabs()
    {
        var store = new SessionStore(_root);
        await store.SaveAsync(new(Workspace, "main", DateTimeOffset.UnixEpoch, Enumerable.Range(0, 60).Select(i => Tab(i + ".cs", lastActive: i)).ToList()));
        Assert.Equal(40, (await store.LoadAsync(Workspace, "main"))!.Tabs.Count);
    }

    [Fact]
    public void APlanSkipsMissingFilesAndFallsBackToTheMostRecentTabWhenTheActiveOneIsGone()
    {
        var record = new SessionRecord(Workspace, "main", DateTimeOffset.UnixEpoch, [Tab("A.cs", 3), Tab("B.cs", 9, active: true), Tab("C.cs", 7), Tab("D.cs", 1)]);

        var all = SessionPlanner.Plan(record, _ => true);
        Assert.Equal("B.cs", Path.GetFileName(all.Active!.Path));
        Assert.Equal(1, all.ActiveIndex);

        var plan = SessionPlanner.Plan(record, path => !path.EndsWith("B.cs", StringComparison.Ordinal) && !path.EndsWith("D.cs", StringComparison.Ordinal));
        Assert.Equal(["A.cs", "C.cs"], plan.Tabs.Select(tab => Path.GetFileName(tab.Path)));
        Assert.Equal(2, plan.Missing);
        Assert.Equal("C.cs", Path.GetFileName(plan.Active!.Path));

        Assert.Same(SessionRestorePlan.Empty, SessionPlanner.Plan(null, _ => true));
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(2, 3, 7)]
    [InlineData(2, 99, 9)]   // past the end of the line: its end, before the line break
    [InlineData(3, 1, 11)]   // the last line has no line break
    [InlineData(9, 4, 14)]   // past the last line: the end of the text
    [InlineData(0, 0, 0)]
    public void ACaretLineAndColumnBecomeAnOffsetInsideTheText(int line, int column, int offset) =>
        Assert.Equal(offset, SessionPlanner.OffsetOf("abc\r\ndefg\r\nhij", line, column));

    [Theory]
    [InlineData(7, 2, "Reopened 7 tabs; 2 files no longer exist")]
    [InlineData(1, 1, "Reopened 1 tab; 1 file no longer exists")]
    [InlineData(3, 0, "Reopened 3 tabs")]
    [InlineData(0, 2, "No tabs reopened; 2 files no longer exist")]
    [InlineData(0, 0, "No saved tabs to reopen")]
    public void TheStatusSaysHowManyTabsCameBackAndHowManyFilesAreGone(int reopened, int missing, string message) =>
        Assert.Equal(message, SessionPlanner.Message(reopened, missing));

    [Fact]
    public void TheBranchOfferNamesTheBranchAndTheTabs()
    {
        Assert.Equal("Switched to feature/login. Reopen the 5 tabs you had here?", SessionPlanner.Offer("feature/login", 5));
        Assert.Equal("Switched to main. Reopen the tab you had here?", SessionPlanner.Offer("main", 1));
        Assert.Equal("Switched to a detached HEAD. Reopen the 2 tabs you had there?", SessionPlanner.Offer(null, 2));
    }

    [Fact]
    public void OnlyACommandLineThatAsksForMoreThanAWorkspaceKeepsTheTabsClosed()
    {
        static bool IsWorkspace(string path) => path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase);
        Assert.False(SessionPlanner.AsksForMoreThanWorkspace([], IsWorkspace));
        Assert.False(SessionPlanner.AsksForMoreThanWorkspace(["C:/src/App.sln"], IsWorkspace));
        Assert.False(SessionPlanner.AsksForMoreThanWorkspace(["--updated-from", "0.1.11"], IsWorkspace));
        Assert.True(SessionPlanner.AsksForMoreThanWorkspace(["C:/src/App.sln", "C:/src/MainWindow.xaml"], IsWorkspace));
    }

    [Fact]
    public void TheSameFilesInAnotherOrderAreTheSameTabs()
    {
        Assert.True(SessionPlanner.SameFiles(["a.cs", "B.cs"], ["b.cs", "A.cs"]));
        Assert.False(SessionPlanner.SameFiles(["a.cs"], ["a.cs", "b.cs"]));
    }

    [Fact]
    public async Task TheBranchIsReadFromHeadAndADetachedHeadHasNone()
    {
        var git = Path.Combine(_root, "App", ".git");
        Directory.CreateDirectory(Path.Combine(_root, "App", "src"));
        Directory.CreateDirectory(git);
        await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/feature/login\n");

        var head = SessionGitHead.FindHeadFile(Path.Combine(_root, "App", "src", "App.csproj"));
        Assert.Equal(Path.Combine(git, "HEAD"), head);
        Assert.Equal(Path.GetDirectoryName(git), SessionGitHead.FindRoot(Path.Combine(_root, "App", "src", "App.csproj")));
        Assert.Equal("feature/login", SessionGitHead.ReadBranch(head!));

        await File.WriteAllTextAsync(head!, "3f786850e387550fdab836ed7e6dc881de23001b\n");
        Assert.Null(SessionGitHead.ReadBranch(head!));
        Assert.Null(SessionGitHead.FindHeadFile(Path.Combine(Path.GetPathRoot(_root)!, "WpfStudio-no-such-folder-" + Guid.NewGuid().ToString("N"), "App.sln")));
    }

    [Fact]
    public async Task AWorktreeIsFollowedToItsOwnHead()
    {
        var worktreeGit = Path.Combine(_root, "repo", ".git", "worktrees", "wt");
        Directory.CreateDirectory(worktreeGit);
        Directory.CreateDirectory(Path.Combine(_root, "wt"));
        await File.WriteAllTextAsync(Path.Combine(worktreeGit, "HEAD"), "ref: refs/heads/topic\n");
        await File.WriteAllTextAsync(Path.Combine(_root, "wt", ".git"), "gitdir: ../repo/.git/worktrees/wt\n");

        var head = SessionGitHead.FindHeadFile(Path.Combine(_root, "wt", "App.sln"));

        Assert.Equal(Path.Combine(worktreeGit, "HEAD"), head);
        Assert.Equal(Path.Combine(_root, "wt"), SessionGitHead.FindRoot(Path.Combine(_root, "wt", "App.sln")));
        Assert.Equal("topic", SessionGitHead.ReadBranch(head!));
    }

    [Fact]
    public async Task SettingsDefaultToOnAndKeepWhatWasChosen()
    {
        var store = new SessionSettingsStore(_root);
        Assert.Equal(new SessionSettings(true, true), await store.LoadAsync());
        await store.SaveAsync(new(ReopenTabs: false, PerBranch: true));
        Assert.Equal(new SessionSettings(false, true), await store.LoadAsync());
    }
}
