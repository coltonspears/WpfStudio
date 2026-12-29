using WpfStudio.App.Features.Git;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.Shell.Tests;

/// <summary>The Git pane's daily actions through its view models, against real repositories, with confirmations answered by a fake.</summary>
public sealed partial class GitDailyWorkTests
{
    [Fact]
    public async Task DiscardAsksFirstRecyclesUntrackedFilesAndShowsEveryFileToTheHook()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        await File.WriteAllTextAsync(f.File("new λ.txt"), "new\n");
        var dialogs = new Answers();
        var bin = new FolderRecycleBin(Path.Combine(f.Container, "recycled"));
        var seen = new List<string>();
        using var model = new GitViewModel(f.Service, new NoDesktop(), _ => Task.FromResult(true))
        {
            Dialogs = dialogs, RecycleBin = bin, BeforeDiscard = (paths, _) => { seen.AddRange(paths); return Task.CompletedTask; },
        };
        await model.SetWorkspaceAsync(f.Root);
        Assert.Equal(2, model.Unstaged.Count);

        dialogs.Confirmations.Enqueue(false);
        await model.DiscardAllCommand.ExecuteAsync(null);
        Assert.Equal(["Discard changes?"], dialogs.Titles);
        Assert.Contains("new λ.txt", dialogs.Messages[0]);
        Assert.Contains("the test bin", dialogs.Messages[0]);
        Assert.Equal("changed\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.True(File.Exists(f.File("new λ.txt")));
        Assert.Empty(seen);

        dialogs.Confirmations.Enqueue(true);
        await model.DiscardAllCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.False(File.Exists(f.File("new λ.txt")));
        Assert.Equal([f.File("new λ.txt")], bin.Recycled);
        Assert.Equal(new[] { f.File("file.cs"), f.File("new λ.txt") }.Order(StringComparer.Ordinal), seen.Order(StringComparer.Ordinal));
        Assert.Empty(model.Unstaged);
        Assert.Empty(model.Staged);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task DiscardIsRefusedWhenNoOneCanConfirmIt()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        using var model = new GitViewModel(f.Service, new NoDesktop()) { RecycleBin = new FolderRecycleBin(Path.Combine(f.Container, "recycled")) };
        await model.SetWorkspaceAsync(f.Root);
        await model.DiscardFileCommand.ExecuteAsync(model.Unstaged.Single());
        Assert.Contains("confirmation", model.Error);
        Assert.Equal("changed\n", await File.ReadAllTextAsync(f.File("file.cs")));
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task DiscardOfSeveralSelectedFilesTakesThemAll()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("second.cs"), "second\n");
        await f.RunAsync("add", "second.cs");
        await f.RunAsync("commit", "-q", "-m", "Second");
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        await File.WriteAllTextAsync(f.File("second.cs"), "changed\n");
        var dialogs = new Answers();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        model.SelectedWorkingChanges = model.Unstaged.ToList();
        dialogs.Confirmations.Enqueue(true);
        await model.DiscardFileCommand.ExecuteAsync(model.Unstaged[0]);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Equal("second\n", await File.ReadAllTextAsync(f.File("second.cs")));
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task SelectedLinesAreStagedFromTheDiff()
    {
        using var f = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n");
        await f.RunAsync("add", "file.cs");
        await f.RunAsync("commit", "-q", "-m", "init");
        await File.WriteAllTextAsync(f.File("file.cs"), "A\nb\nc\nd\ne\nf\ng\nh\ni\nJ\n");
        using var model = new GitViewModel(f.Service, new NoDesktop(), _ => Task.FromResult(true));
        await model.SetWorkspaceAsync(f.Root);
        model.SelectedUnstaged = model.Unstaged.Single();
        await model.WhenLoadedAsync();
        Assert.False(model.StageSelectedLinesCommand.CanExecute(null));
        model.DiffSelection = PatchSelection.Of([10], [10]);
        Assert.True(model.StageSelectedLinesCommand.CanExecute(null));
        await model.StageSelectedLinesCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Equal("a\nb\nc\nd\ne\nf\ng\nh\ni\nJ\n", await f.RunAsync("show", ":file.cs"));
        Assert.Equal("A\nb\nc\nd\ne\nf\ng\nh\ni\nJ\n", await File.ReadAllTextAsync(f.File("file.cs")));
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task AmendLoadsTheLastCommitAndAsksBeforeRewritingAPushedOne()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.AddRemoteAsync();
        await File.WriteAllTextAsync(f.File("a.txt"), "a\n");
        await f.RunAsync("add", "a.txt");
        await f.RunAsync("commit", "-q", "-m", "Add a");
        var dialogs = new Answers();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        Assert.Equal("Stage at least one change.", model.CommitBlockedReason);

        model.IsAmending = true;
        await UntilAsync(() => model.LastCommit is not null);
        Assert.Equal("Add a", model.CommitMessage);
        Assert.Contains("a.txt", model.AmendSummary);
        Assert.Equal("", model.CommitAndPushBlockedReason);
        model.CommitMessage = "Add a, amended";
        await model.CommitChangesCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.False(model.IsAmending);
        Assert.Equal("Add a, amended", (await f.RunAsync("log", "-1", "--format=%s")).Trim());
        Assert.Equal("2", (await f.RunAsync("rev-list", "--count", "HEAD")).Trim());
        Assert.Empty(dialogs.Titles);

        await f.RunAsync("push", "-q");
        model.IsAmending = true;
        await UntilAsync(() => model.LastCommit is not null);
        Assert.Contains("origin/main", model.CommitAndPushBlockedReason);
        model.CommitMessage = "Rewritten";
        dialogs.Confirmations.Enqueue(false);
        await model.CommitChangesCommand.ExecuteAsync(null);
        Assert.Equal(["Amend a pushed commit?"], dialogs.Titles);
        Assert.Equal("Add a, amended", (await f.RunAsync("log", "-1", "--format=%s")).Trim());

        // Unticking restores what was typed before amending.
        model.IsAmending = false;
        model.CommitMessage = "Draft";
        model.IsAmending = true;
        await UntilAsync(() => model.LastCommit is not null);
        model.IsAmending = false;
        Assert.Equal("Draft", model.CommitMessage);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task UndoLastCommitKeepsItsChangesStagedAndItsMessage()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("a.txt"), "a\n");
        await f.RunAsync("add", "a.txt");
        await f.RunAsync("commit", "-q", "-m", "Add a");
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        await model.UndoLastCommitCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Equal("Add a", model.CommitMessage);
        Assert.Equal("a.txt", model.Staged.Single().Path);
        Assert.Equal("1", (await f.RunAsync("rev-list", "--count", "HEAD")).Trim());
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task SwitchRefusedForLocalChangesOffersStashAndRetry()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("branch", "other");
        await File.WriteAllTextAsync(f.File("file.cs"), "dirty\n");
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        model.SelectedBranch = "other";
        await model.SwitchBranchCommand.ExecuteAsync(null);
        Assert.Contains("Commit or stash", model.Error);
        Assert.True(model.CanStashAndRetry);
        Assert.Equal("main", model.Branch);

        await model.StashAndRetryCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Equal("other", model.Branch);
        Assert.False(model.CanStashAndRetry);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        var stash = Assert.Single(model.Stashes);
        Assert.Equal("Before switch branch", stash.Message);

        model.SelectedStash = stash;
        await model.PopStashCommand.ExecuteAsync(null);
        Assert.Equal("dirty\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Empty(model.Stashes);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task StashTabStashesAppliesAndDropsAfterConfirming()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        await File.WriteAllTextAsync(f.File("new.txt"), "new\n");
        var dialogs = new Answers();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        model.StashMessage = "Experiment";
        model.StashIncludeUntracked = true;
        await model.StashChangesCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Empty(model.Unstaged);
        model.SelectedStash = Assert.Single(model.Stashes);
        Assert.Equal("Experiment", model.SelectedStash.Message);
        await model.ApplyStashCommand.ExecuteAsync(null);
        Assert.True(File.Exists(f.File("new.txt")));
        Assert.Single(model.Stashes);

        model.SelectedStash = model.Stashes.Single();
        dialogs.Confirmations.Enqueue(false);
        await model.DropStashCommand.ExecuteAsync(null);
        Assert.Single(model.Stashes);
        dialogs.Confirmations.Enqueue(true);
        await model.DropStashCommand.ExecuteAsync(null);
        Assert.Empty(model.Stashes);
        Assert.Equal(2, dialogs.Titles.Count);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task BranchDeleteNamesCommitsOnlyThatBranchHasAndAsksTwice()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("switch", "-q", "-c", "topic");
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Only on topic");
        await f.RunAsync("switch", "-q", "main");
        await f.RunAsync("branch", "merged");
        var dialogs = new Answers();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        var branches = model.BranchManager;
        Assert.Contains(branches.VisibleRefs, r => r.IsLocal && r.IsHead && r.Name == "main");

        branches.SelectedRef = branches.VisibleRefs.Single(r => r.IsLocal && r.Name == "merged");
        dialogs.Confirmations.Enqueue(true);
        await branches.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(["Delete branch?"], dialogs.Titles);
        Assert.DoesNotContain(branches.VisibleRefs, r => r.Name == "merged");

        branches.SelectedRef = branches.VisibleRefs.Single(r => r.IsLocal && r.Name == "topic");
        dialogs.Confirmations.Enqueue(true);
        dialogs.Confirmations.Enqueue(false);
        await branches.DeleteCommand.ExecuteAsync(null);
        Assert.Equal("Delete unmerged commits?", dialogs.Titles[^1]);
        Assert.Contains("Only on topic", dialogs.Messages[^1]);
        Assert.Contains(branches.VisibleRefs, r => r.Name == "topic");

        // Names are checked as they are typed.
        branches.NewName = "bad name";
        Assert.NotNull(branches.NameProblem);
        Assert.False(branches.RenameCommand.CanExecute(null));
        branches.NewName = "main";
        Assert.NotNull(branches.NameProblem);
        branches.NewName = "topic-renamed";
        Assert.Null(branches.NameProblem);
        await branches.RenameCommand.ExecuteAsync(null);
        Assert.Contains(branches.VisibleRefs, r => r.Name == "topic-renamed");
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task HardResetAsksAgainNamingUncommittedFilesAndShowsThemToTheHook()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "second\n");
        await f.RunAsync("commit", "-q", "-am", "Second");
        await File.WriteAllTextAsync(f.File("file.cs"), "dirty\n");
        var dialogs = new Answers();
        var seen = new List<string>();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs, BeforeDiscard = (paths, _) => { seen.AddRange(paths); return Task.CompletedTask; } };
        await model.SetWorkspaceAsync(f.Root);
        var initial = model.CommitHistory.History.Single(c => c.Subject == "Initial commit");

        dialogs.Confirmations.Enqueue(true);
        dialogs.Confirmations.Enqueue(false);
        await model.CommitHistory.ResetHardCommand.ExecuteAsync(initial);
        Assert.Equal(["Reset main (hard)", "Discard uncommitted changes"], dialogs.Titles);
        Assert.Contains("Second", dialogs.Messages[0]);
        Assert.Contains("file.cs", dialogs.Messages[1]);
        Assert.Equal("dirty\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Empty(seen);

        dialogs.Confirmations.Enqueue(true);
        dialogs.Confirmations.Enqueue(true);
        await model.CommitHistory.ResetHardCommand.ExecuteAsync(initial);
        Assert.Equal("", model.Error);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Equal([f.File("file.cs")], seen);
        Assert.Equal("Initial commit", model.CommitHistory.History[0].Subject);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task HistoryActionsAndSearch()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("switch", "-q", "-c", "side");
        await File.WriteAllTextAsync(f.File("side.txt"), "side\n");
        await f.RunAsync("add", "side.txt");
        await f.RunAsync("commit", "-q", "-m", "Side change");
        await f.RunAsync("switch", "-q", "main");
        var side = (await f.RunAsync("rev-parse", "side")).Trim();
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        var history = model.CommitHistory;

        await history.CherryPickCommand.ExecuteAsync(new GitCommit(side, side[..7], "x", "", "Side change"));
        Assert.Equal("", model.Error);
        Assert.Equal("Side change", history.History[0].Subject);
        await history.RevertCommand.ExecuteAsync(history.History[0]);
        Assert.StartsWith("Revert", history.History[0].Subject);

        history.BranchHereCommand.Execute(history.History.Single(c => c.Subject == "Initial commit"));
        Assert.True(history.IsRefFormOpen);
        history.RefName = "side";
        Assert.NotNull(history.RefProblem);
        history.RefName = "from-initial";
        history.SwitchToNewRef = false;
        await history.CreateRefCommand.ExecuteAsync(null);
        Assert.False(history.IsRefFormOpen);
        Assert.Equal((await f.RunAsync("rev-list", "--max-parents=0", "HEAD")).Trim(), (await f.RunAsync("rev-parse", "from-initial")).Trim());

        history.TagHereCommand.Execute(history.History[0]);
        Assert.True(history.IsTagForm);
        history.RefName = "v1";
        history.RefMessage = "Release";
        await history.CreateRefCommand.ExecuteAsync(null);
        Assert.Equal("tag", (await f.RunAsync("cat-file", "-t", "v1")).Trim());

        history.SearchKind = GitHistorySearchKind.Path;
        history.HistoryFilter = "side.txt";
        Assert.Equal(history.History.Count, history.VisibleHistory.Count);
        await history.SearchHistoryCommand.ExecuteAsync(null);
        Assert.True(history.IsSearchResult);
        Assert.Equal(2, history.VisibleHistory.Count);
        Assert.Contains("following renames", history.HistoryHeading);
        history.SearchKind = GitHistorySearchKind.Loaded;
        Assert.False(history.IsSearchResult);
        Assert.Contains("side.txt", history.HistoryFilter);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task ANewFileIsLeftOutWithARuleInGitIgnore()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        await File.WriteAllTextAsync(f.File("trace.log"), "1\n");
        await File.WriteAllTextAsync(f.File("other.log"), "2\n");
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);

        // Git goes on following what it already has, and a file at the root has no folder to leave out.
        Assert.False(model.IgnoreFileCommand.CanExecute(model.Unstaged.Single(change => change.Path == "file.cs")));
        var log = model.Unstaged.Single(change => change.Path == "trace.log");
        Assert.False(model.IgnoreFolderCommand.CanExecute(log));

        await model.IgnoreExtensionCommand.ExecuteAsync(log);

        Assert.Equal("*.log\n", await File.ReadAllTextAsync(f.File(".gitignore")));
        Assert.Equal([".gitignore", "file.cs"], model.Unstaged.Select(change => change.Path).Order(StringComparer.Ordinal));
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task PullModeIsRememberedAndCompareListsDifferences()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("tag", "v1");
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        Assert.Equal(GitPullMode.FastForwardOnly, model.PullMode);
        model.PullMode = GitPullMode.Rebase;
        await UntilAsync(async () => (await f.Service.LoadAsync(f.Root)).Daily.PullMode == GitPullMode.Rebase);

        model.CompareFileCommand.Execute(model.Unstaged.Single());
        Assert.Equal(GitViewModel.CompareTab, model.SelectedTab);
        Assert.Equal("file.cs", model.Compare.Path);
        model.Compare.Target = model.Compare.Targets.Single(t => t.Label == "v1");
        await model.Compare.CompareCommand.ExecuteAsync(null);
        var file = Assert.Single(model.Compare.Files);
        await UntilAsync(() => model.Compare.Diff is not null);
        Assert.Equal(("original\n", "changed\n"), (model.Compare.Diff!.Before, model.Compare.Diff.After));
        Assert.Equal("file.cs", file.Path);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task NewBranchBoxesOfferTheFoldersTheBranchesAreNamedUnderAndKeepWhatIsTyped()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        foreach (var branch in new[] { "feature/search", "feature/export", "users/ana/spike" }) await f.RunAsync("branch", branch);
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        string[] offered = ["feature/", "users/ana/", "bugfix/", "hotfix/", "release/"];
        Assert.Equal(offered, model.NewBranchChoices.Items);
        Assert.Equal(offered, model.BranchManager.NameChoices.Items);

        // A folder is picked, the rest typed: the name and Git's check follow the box.
        model.NewBranchChoices.Text = "feature/";
        Assert.Equal("feature/", model.NewBranchName);
        Assert.NotNull(model.NewBranchProblem);
        model.NewBranchChoices.Text = "feature/picker";
        Assert.Equal("feature/picker", model.NewBranchName);
        Assert.Null(model.NewBranchProblem);
        // A name in no folder is taken as typed, and a name set elsewhere shows in the box.
        model.NewBranchName = "spike";
        Assert.Equal("spike", model.NewBranchChoices.Text);
        model.BranchManager.NameChoices.Text = "users/ana/rename";
        Assert.Equal("users/ana/rename", model.BranchManager.NewName);
        Assert.Null(model.BranchManager.NameProblem);

        // The refresh after creating a branch in no folder finds the same folders, so the box's list is not replaced.
        var items = model.NewBranchChoices.Items;
        await model.CreateBranchCommand.ExecuteAsync(null);
        Assert.Equal("spike", (await f.RunAsync("branch", "--show-current")).Trim());
        Assert.Same(items, model.NewBranchChoices.Items);
        Assert.Equal("", model.NewBranchChoices.Text);
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task AnAuthorSearchOffersTheLoadedCommitsAuthorsAndPickingOneSearchesAllHistory()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Second by the test");
        await f.RunAsync("-c", "user.name=Other Person", "commit", "-q", "--allow-empty", "-m", "By someone else");
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        var history = model.CommitHistory;
        Assert.Equal(["WpfStudio test", "Other Person"], history.Authors);
        Assert.False(history.IsAuthorSearch);

        history.SearchKind = GitHistorySearchKind.Author;
        Assert.True(history.IsAuthorSearch);
        history.ChosenAuthor = "Other Person";
        Assert.Equal("Other Person", history.HistoryFilter);
        // Picking an author starts the search; wait for it to end, not for its first sign: the flag is set before the
        // list is filled, and with no UI thread here the rest of the search runs on while the test reads the list.
        await (history.SearchHistoryCommand.ExecutionTask ?? Task.CompletedTask);
        Assert.True(history.IsSearchResult);
        Assert.Equal(["By someone else"], history.VisibleHistory.Select(c => c.Subject));
        Assert.Contains("by authors matching \"Other Person\"", history.HistoryHeading, StringComparison.Ordinal);

        // Typing another name puts the list back to its prompt; any name can still be searched for.
        history.HistoryFilter = "WpfStudio";
        Assert.Null(history.ChosenAuthor);
        Assert.False(history.IsSearchResult);
        history.SearchKind = GitHistorySearchKind.Loaded;
        Assert.False(history.IsAuthorSearch);
        await model.WhenLoadedAsync();
    }

    /// <summary>Answers confirmations from a queue (none queued: declined) and records what was asked.</summary>
    private sealed class Answers : IUserDialogService
    {
        public Queue<bool> Confirmations { get; } = new();
        public List<string> Titles { get; } = [];
        public List<string> Messages { get; } = [];
        public Task<bool> ConfirmAsync(string title, string message)
        {
            Titles.Add(title);
            Messages.Add(message);
            return Task.FromResult(Confirmations.TryDequeue(out var answer) && answer);
        }
        public Task<SaveDecision> AskSaveAsync(string documentName) => Task.FromResult(SaveDecision.Cancel);
        public Task<string?> PromptAsync(string title, string message, string defaultValue = "") => Task.FromResult<string?>(null);
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
    }

    /// <summary>Moves "recycled" files into a folder, so tests see what would reach the Recycle Bin.</summary>
    private sealed class FolderRecycleBin(string folder) : IGitRecycleBin
    {
        public List<string> Recycled { get; } = [];
        public string Name => "the test bin";
        public void Recycle(string path)
        {
            Directory.CreateDirectory(folder);
            File.Move(path, Path.Combine(folder, Guid.NewGuid().ToString("N")));
            Recycled.Add(path);
        }
    }

    private sealed class NoDesktop : IDesktopService
    {
        public void Reveal(string path) { }
        public void OpenUrl(string url) { }
    }
}
