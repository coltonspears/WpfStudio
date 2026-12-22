using WpfStudio.App.Features.Git;
using WpfStudio.Core.Git;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Work that must never be lost: edits that only reach the disk when open documents are saved, untracked and ignored files a
/// command would write over, and changes recorded only in a merge commit.
/// </summary>
public sealed partial class GitDailyWorkTests
{
    [Fact]
    public async Task HardResetAsksAboutEditsThatOnlyReachTheDiskWhenDocumentsAreSaved()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("second.cs"), "second\n");
        await f.RunAsync("add", "second.cs");
        await f.RunAsync("commit", "-q", "-m", "Second");
        var dialogs = new Answers();
        var seen = new List<string>();
        // file.cs is clean on disk; the editor holds an unsaved edit that saving writes out.
        Task<bool> Save(CancellationToken _)
        {
            File.WriteAllText(f.File("file.cs"), "unsaved edit\n");
            return Task.FromResult(true);
        }
        using var model = new GitViewModel(f.Service, new NoDesktop(), Save) { Dialogs = dialogs, BeforeDiscard = (paths, _) => { seen.AddRange(paths); return Task.CompletedTask; } };
        await model.SetWorkspaceAsync(f.Root);
        var head = model.CommitHistory.History[0];

        dialogs.Confirmations.Enqueue(true);
        dialogs.Confirmations.Enqueue(false);
        await model.CommitHistory.ResetHardCommand.ExecuteAsync(head);
        Assert.Equal(["Reset main (hard)", "Discard uncommitted changes"], dialogs.Titles);
        Assert.Contains("file.cs", dialogs.Messages[1]);
        Assert.Equal("unsaved edit\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Empty(seen);

        dialogs.Confirmations.Enqueue(true);
        dialogs.Confirmations.Enqueue(true);
        await model.CommitHistory.ResetHardCommand.ExecuteAsync(head);
        Assert.Equal([f.File("file.cs")], seen);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task DiscardDescribesWhatIsOnDiskAfterDocumentsAreSaved()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        var dialogs = new Answers();
        Task<bool> Save(CancellationToken _)
        {
            File.WriteAllText(f.File("file.cs"), "one\ntwo\nthree\nfour\n");
            return Task.FromResult(true);
        }
        using var model = new GitViewModel(f.Service, new NoDesktop(), Save) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        dialogs.Confirmations.Enqueue(false);
        await model.DiscardFileCommand.ExecuteAsync(model.Unstaged.Single());
        // Four added lines and one removed, as saved; not the one-line change read before saving.
        Assert.Contains("5 lines changed", dialogs.Messages.Single());
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task HardResetRefusesToWriteOverUntrackedOrIgnoredFiles()
    {
        using var f = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(f.File(".gitignore"), "*.log\n");
        await File.WriteAllTextAsync(f.File("kept.txt"), "old\n");
        await File.WriteAllTextAsync(f.File("build.log"), "old log\n");
        await f.RunAsync("add", ".gitignore", "kept.txt");
        await f.RunAsync("add", "-f", "build.log");
        await f.RunAsync("commit", "-q", "-m", "With files");
        var target = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await f.RunAsync("rm", "-q", "--cached", "kept.txt", "build.log");
        await f.RunAsync("commit", "-q", "-m", "Untrack them");
        await File.WriteAllTextAsync(f.File("kept.txt"), "new work\n");
        await File.WriteAllTextAsync(f.File("build.log"), "new log\n");

        var impact = await f.Service.GetResetImpactAsync(f.Root, target);
        Assert.Equal(["build.log", "kept.txt"], impact.Overwritten.Order(StringComparer.Ordinal));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.ResetAsync(f.Root, GitResetMode.Hard, target));
        Assert.Contains("kept.txt", error.Message);
        Assert.Equal("new work\n", await File.ReadAllTextAsync(f.File("kept.txt")));
        Assert.Equal("new log\n", await File.ReadAllTextAsync(f.File("build.log")));
        // Soft and mixed resets leave working files alone, so they go ahead.
        await f.Service.ResetAsync(f.Root, GitResetMode.Mixed, target);
        Assert.Equal("new work\n", await File.ReadAllTextAsync(f.File("kept.txt")));
    }

    [Fact]
    public async Task HardResetFromThePaneRefusesBeforeAskingWhenUntrackedFilesWouldBeOverwritten()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("rm", "-q", "--cached", "file.cs");
        await f.RunAsync("commit", "-q", "-m", "Untrack file.cs");
        await File.WriteAllTextAsync(f.File("file.cs"), "new work\n");
        var dialogs = new Answers();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        dialogs.Confirmations.Enqueue(true);
        dialogs.Confirmations.Enqueue(true);
        await model.CommitHistory.ResetHardCommand.ExecuteAsync(model.CommitHistory.History.Single(c => c.Subject == "Initial commit"));
        Assert.Contains("file.cs", model.Error);
        Assert.Empty(dialogs.Titles);
        Assert.Equal("new work\n", await File.ReadAllTextAsync(f.File("file.cs")));
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task FixupRefusesToRewriteAcrossAMergeCommit()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("a.txt"), "a\n");
        await f.RunAsync("add", "a.txt");
        await f.RunAsync("commit", "-q", "-m", "Add a");
        var target = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await f.RunAsync("switch", "-q", "-c", "side", "HEAD~1");
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Side");
        await f.RunAsync("switch", "-q", "main");
        // A file added only in the merge commit itself: a rebase that drops the merge would lose it.
        await f.RunAsync("merge", "-q", "--no-ff", "--no-commit", "side");
        await File.WriteAllTextAsync(f.File("merge-only.txt"), "merge\n");
        await f.RunAsync("add", "merge-only.txt");
        await f.RunAsync("commit", "-q", "--no-edit");
        await File.WriteAllTextAsync(f.File("a.txt"), "a fixed\n");
        await f.RunAsync("add", "a.txt");
        var head = (await f.RunAsync("rev-parse", "HEAD")).Trim();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.FixupAsync(f.Root, target));
        Assert.Contains("merge", error.Message);
        Assert.Equal(head, (await f.RunAsync("rev-parse", "HEAD")).Trim());
        Assert.Equal("merge\n", await File.ReadAllTextAsync(f.File("merge-only.txt")));
        Assert.Equal("a fixed\n", await f.RunAsync("show", ":a.txt"));
        // The fix-up list offers only commits with no merge after them.
        Assert.DoesNotContain((await f.Service.GetUnpushedCommitsAsync(f.Root, 30)), c => c.Id == target);
    }

    [Fact]
    public async Task FixupRefusesWhenAPublishedMergeComesAfterTheTarget()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.AddRemoteAsync();
        await f.RunAsync("switch", "-q", "-c", "feature");
        await File.WriteAllTextAsync(f.File("a.txt"), "a\n");
        await f.RunAsync("add", "a.txt");
        await f.RunAsync("commit", "-q", "-m", "Local A");
        var target = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await f.RunAsync("switch", "-q", "main");
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Main work (pushed)");
        await f.RunAsync("push", "-q");
        await f.RunAsync("switch", "-q", "feature");
        await f.RunAsync("merge", "-q", "--no-ff", "--no-commit", "main");
        await File.WriteAllTextAsync(f.File("merge-only.txt"), "merge\n");
        await f.RunAsync("add", "merge-only.txt");
        await f.RunAsync("commit", "-q", "--no-edit");
        await File.WriteAllTextAsync(f.File("a.txt"), "a fixed\n");
        await f.RunAsync("add", "a.txt");
        var head = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.FixupAsync(f.Root, target));
        Assert.Equal(head, (await f.RunAsync("rev-parse", "HEAD")).Trim());
        Assert.True(File.Exists(f.File("merge-only.txt")));
        Assert.Empty(await f.Service.GetUnpushedCommitsAsync(f.Root, 30));
    }

    // ------------------------------------------------------------------ Neighbouring actions and ignored files

    /// <summary>A repository where branch "side" tracks build.log, which main ignores and has an ignored local copy of.</summary>
    private static async Task<Fixture> IgnoredObstructionAsync()
    {
        var f = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(f.File(".gitignore"), "*.log\n");
        await File.WriteAllTextAsync(f.File("file.cs"), "original\n");
        await f.RunAsync("add", ".gitignore", "file.cs");
        await f.RunAsync("commit", "-q", "-m", "Initial commit");
        await f.RunAsync("switch", "-q", "-c", "side");
        await File.WriteAllTextAsync(f.File("build.log"), "tracked on side\n");
        await f.RunAsync("add", "-f", "build.log");
        await f.RunAsync("commit", "-q", "-m", "Track build.log");
        await f.RunAsync("switch", "-q", "main");
        await File.WriteAllTextAsync(f.File("build.log"), "my local log\n");
        return f;
    }

    [Fact]
    public async Task SwitchRefusesToWriteOverAnIgnoredFile()
    {
        using var f = await IgnoredObstructionAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.SwitchBranchAsync(f.Root, "side"));
        Assert.Contains("build.log", error.Message);
        Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));
        Assert.Equal("main", (await f.Service.LoadAsync(f.Root)).Branch);
    }

    [Fact]
    public async Task MergeRefusesToWriteOverAnIgnoredFile()
    {
        using var f = await IgnoredObstructionAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.MergeAsync(f.Root, "side"));
        Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));
    }

    [Fact]
    public async Task CherryPickRefusesToWriteOverAnIgnoredFile()
    {
        using var f = await IgnoredObstructionAsync();
        var side = (await f.RunAsync("rev-parse", "side")).Trim();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.CherryPickAsync(f.Root, side, false));
        Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));
    }

    [Fact]
    public async Task RevertRefusesToWriteOverAnIgnoredFile()
    {
        using var f = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(f.File(".gitignore"), "*.log\n");
        await File.WriteAllTextAsync(f.File("build.log"), "tracked\n");
        await f.RunAsync("add", ".gitignore");
        await f.RunAsync("add", "-f", "build.log");
        await f.RunAsync("commit", "-q", "-m", "Track build.log");
        await f.RunAsync("rm", "-q", "build.log");
        await f.RunAsync("commit", "-q", "-m", "Remove build.log");
        var removal = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await File.WriteAllTextAsync(f.File("build.log"), "my local log\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.RevertAsync(f.Root, removal, false));
        Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));
    }

    [Fact]
    public async Task CheckoutOfARemoteBranchAndPullRefuseToWriteOverAnIgnoredFile()
    {
        using var f = await IgnoredObstructionAsync();
        await f.AddRemoteAsync();
        await f.RunAsync("push", "-q", "origin", "side");
        await f.RunAsync("fetch", "-q");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.CheckoutTrackingAsync(f.Root, "origin/side", "side-copy"));
        Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.CreateBranchAsync(f.Root, "from-side", "side", switchTo: true));
        Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));

        // main on the remote moves to side's commit, so pull would bring build.log in.
        await f.RunAsync("push", "-q", "origin", "side:main");
        foreach (var mode in new[] { GitPullMode.FastForwardOnly, GitPullMode.Merge, GitPullMode.Rebase })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.PullAsync(f.Root, mode));
            Assert.Equal("my local log\n", await File.ReadAllTextAsync(f.File("build.log")));
            Assert.Equal("Initial commit", (await f.RunAsync("log", "-1", "--format=%s")).Trim());
        }
    }

    [Fact]
    public async Task StashWithUntrackedFilesKeepsIgnoredFilesAndApplyNeverWritesOverThem()
    {
        using var f = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(f.File(".gitignore"), "*.log\n");
        await File.WriteAllTextAsync(f.File("file.cs"), "original\n");
        await f.RunAsync("add", ".gitignore", "file.cs");
        await f.RunAsync("commit", "-q", "-m", "Initial commit");
        await File.WriteAllTextAsync(f.File("build.log"), "ignored\n");
        await File.WriteAllTextAsync(f.File("new.txt"), "untracked\n");
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        await f.Service.StashAsync(f.Root, null, includeUntracked: true, keepIndex: false);
        Assert.Equal("ignored\n", await File.ReadAllTextAsync(f.File("build.log")));
        // An untracked file now where the stash holds one: applying must not replace it.
        await File.WriteAllTextAsync(f.File("new.txt"), "newer\n");
        var stash = (await f.Service.LoadAsync(f.Root)).Daily.Stashes.Single();
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.ApplyStashAsync(f.Root, stash, pop: true));
        Assert.Equal("newer\n", await File.ReadAllTextAsync(f.File("new.txt")));
        Assert.Single((await f.Service.LoadAsync(f.Root)).Daily.Stashes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscardOfAStagedDeletionRecyclesTheFileRecreatedAtItsPath(bool all)
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("rm", "-q", "file.cs");
        await File.WriteAllTextAsync(f.File("file.cs"), "new work\n");   // staged "D" and untracked "??" at the same path
        var dialogs = new Answers();
        var bin = new FolderRecycleBin(Path.Combine(f.Container, "recycled"));
        using var model = new GitViewModel(f.Service, new NoDesktop(), _ => Task.FromResult(true)) { Dialogs = dialogs, RecycleBin = bin };
        await model.SetWorkspaceAsync(f.Root);
        dialogs.Confirmations.Enqueue(true);
        if (all) await model.DiscardAllCommand.ExecuteAsync(null);
        else await model.DiscardStagedFileCommand.ExecuteAsync(model.Staged.Single());
        Assert.Equal("", model.Error);
        Assert.Contains("untracked file will be moved to the test bin", dialogs.Messages.Single());
        Assert.Equal([f.File("file.cs")], bin.Recycled);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task StashAndRetryThatFailsSaysWhereTheChangesAreAndRefreshes()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        var remote = await f.AddRemoteAsync();
        var other = Path.Combine(f.Container, "other");
        await f.RunInAsync(f.Container, "clone", "-q", remote, other);
        await f.RunInAsync(other, "-c", "user.name=O", "-c", "user.email=o@example.invalid", "commit", "-q", "--allow-empty", "-m", "Theirs");
        await f.RunInAsync(other, "push", "-q");
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Mine");   // diverged: a fast-forward pull fails
        await File.WriteAllTextAsync(f.File("file.cs"), "dirty\n");
        using var model = new GitViewModel(f.Service, new NoDesktop());
        await model.SetWorkspaceAsync(f.Root);
        var reloads = 0;
        model.WorkspaceFilesChanged += () => reloads++;
        await model.PullWithModeCommand.ExecuteAsync(null);
        Assert.Contains("Commit or stash", model.Error);
        Assert.True(model.CanStashAndRetry);
        Assert.Equal(0, reloads);   // a refusal changed no file

        await model.StashAndRetryCommand.ExecuteAsync(null);
        Assert.Equal(1, reloads);   // the stash changed working files before the pull failed
        Assert.Contains("stash", model.Error);
        Assert.Contains("Before pull", model.Error);
        Assert.Contains("Stashes", model.Error);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Empty(model.Unstaged);
        Assert.Single(model.Stashes);
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task DiscardThatStopsPartWayNamesWhatIsAlreadyInTheRecycleBin()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt" }) await File.WriteAllTextAsync(f.File(name), name + "\n");
        await f.RunAsync("add", "a.txt");   // a new file: recycled, then unstaged
        var dialogs = new Answers();
        var bin = new FailingRecycleBin(new FolderRecycleBin(Path.Combine(f.Container, "recycled")), failOn: f.File("b.txt"));
        using var model = new GitViewModel(f.Service, new NoDesktop(), _ => Task.FromResult(true)) { Dialogs = dialogs, RecycleBin = bin };
        await model.SetWorkspaceAsync(f.Root);
        var reloads = 0;
        model.WorkspaceFilesChanged += () => reloads++;
        dialogs.Confirmations.Enqueue(true);
        await model.DiscardAllCommand.ExecuteAsync(null);
        Assert.Equal(1, reloads);   // a.txt was already recycled when the discard stopped
        Assert.Contains("b.txt", model.Error);
        Assert.Contains("a.txt", model.Error);
        Assert.Contains("the test bin", model.Error);
        Assert.False(File.Exists(f.File("a.txt")));
        Assert.True(File.Exists(f.File("b.txt")));
        Assert.True(File.Exists(f.File("c.txt")));
        // The pane shows what is there now, not the list from before the discard.
        Assert.DoesNotContain(model.Staged.Concat(model.Unstaged), change => change.Path == "a.txt");   // recycled and unstaged, not left staged without its file
        Assert.Contains(model.Unstaged, change => change.Path == "b.txt");
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    private sealed class FailingRecycleBin(IGitRecycleBin inner, string failOn) : IGitRecycleBin
    {
        public string Name => inner.Name;

        public void Recycle(string path)
        {
            if (path == failOn) throw new IOException("The file is in use.");
            inner.Recycle(path);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LinesAreRefusedWhenSavingChangedTheFileSinceTheDiffWasShown(bool discard)
    {
        using var f = await Fixture.CreateAsync();
        const string committed = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n";
        await File.WriteAllTextAsync(f.File("file.cs"), committed);
        await f.RunAsync("add", "file.cs");
        await f.RunAsync("commit", "-q", "-m", "init");
        await File.WriteAllTextAsync(f.File("file.cs"), "A\nb\nc\nd\ne\nf\ng\nh\ni\nj\n");
        var dialogs = new Answers();
        var save = false;
        // The editor holds a different, unsaved edit of the same line: the diff on screen does not show it.
        Task<bool> Save(CancellationToken _)
        {
            if (save) File.WriteAllText(f.File("file.cs"), "Z\nb\nc\nd\ne\nf\ng\nh\ni\nj\n");
            return Task.FromResult(true);
        }
        using var model = new GitViewModel(f.Service, new NoDesktop(), Save) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        model.SelectedUnstaged = model.Unstaged.Single();
        await model.WhenLoadedAsync();
        save = true;
        model.DiffSelection = PatchSelection.Of([1], [1]);
        dialogs.Confirmations.Enqueue(true);
        await (discard ? model.DiscardSelectedLinesCommand : model.StageSelectedLinesCommand).ExecuteAsync(null);
        Assert.Contains("changed since the diff was shown", model.Error);
        Assert.Equal("Z\nb\nc\nd\ne\nf\ng\nh\ni\nj\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Equal(committed, await f.RunAsync("show", ":file.cs"));
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }

    [Fact]
    public async Task LineDiscardIsRefusedForMixedLineEndingsThatGitWouldConvert()
    {
        using var f = await Fixture.CreateAsync();
        await f.RunAsync("config", "core.autocrlf", "true");
        await File.WriteAllTextAsync(f.File("w.cs"), "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n");
        await f.RunAsync("add", "w.cs");
        await f.RunAsync("commit", "-q", "-m", "init");
        // Windows line endings, except line 6; lines 2 and 10 changed.
        const string working = "one\r\nTWO\r\nthree\r\nfour\r\nfive\r\nsix\nseven\r\neight\r\nnine\r\nTEN\r\n";
        await File.WriteAllTextAsync(f.File("w.cs"), working);
        var change = (await f.Service.LoadAsync(f.Root)).Changes.Single();
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([10], [10]), staged: false, discard: true));
        Assert.Contains("line endings", problem.Message);
        Assert.Equal(working, await File.ReadAllTextAsync(f.File("w.cs")));
        // Staging lines reads the file and writes only the index, so it stays allowed.
        await f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([10], [10]), staged: false, discard: false);
        Assert.Equal(working, await File.ReadAllTextAsync(f.File("w.cs")));
    }

    [Fact]
    public async Task BranchDeleteSaysWhenItsCommitsAreKeptOnlyByRemoteBranchesAsLastFetched()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        var remote = await f.AddRemoteAsync();
        await f.RunAsync("switch", "-q", "-c", "topic");
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Pushed, then deleted on the server");
        await f.RunAsync("push", "-q", "origin", "topic");
        await f.RunAsync("switch", "-q", "main");
        await f.RunInAsync(remote, "branch", "-D", "topic");   // origin/topic is now stale here
        var dialogs = new Answers();
        using var model = new GitViewModel(f.Service, new NoDesktop()) { Dialogs = dialogs };
        await model.SetWorkspaceAsync(f.Root);
        var branches = model.BranchManager;
        branches.SelectedRef = branches.VisibleRefs.Single(r => r.IsLocal && r.Name == "topic");
        await branches.DeleteCommand.ExecuteAsync(null);
        var question = dialogs.Messages.Single();
        Assert.DoesNotContain("nothing is lost", question);
        Assert.Contains("origin/topic", question);
        Assert.Contains("as last fetched", question);
        Assert.Contains(branches.VisibleRefs, r => r.IsLocal && r.Name == "topic");
        // A refresh at the end of the last action may still be loading a diff or history; the repository is deleted next.
        await model.WhenLoadedAsync();
    }
}
