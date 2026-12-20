using System.Diagnostics;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Git;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Git;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

public sealed class GitIntegrationTests
{
    [Fact]
    public async Task UnbornStageAndUnstageOnlyChangeIndexAndUseLiteralPaths()
    {
        using var fixture = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(fixture.File("note[1] λ.txt"), "new file");
        await File.WriteAllTextAsync(fixture.File("note1 λ.txt"), "unrelated");
        var snapshot = await fixture.Service.LoadAsync(fixture.Root);
        Assert.Equal("main", snapshot.Branch);
        Assert.Empty(snapshot.History);
        await fixture.Service.StageAsync(fixture.Root, snapshot.Changes.Single(x => x.Path == "note[1] λ.txt"));
        snapshot = await fixture.Service.LoadAsync(fixture.Root);
        Assert.Single(snapshot.Changes, x => x.IsStaged);
        await fixture.Service.UnstageAsync(fixture.Root, snapshot.Changes.Single(x => x.IsStaged));
        snapshot = await fixture.Service.LoadAsync(fixture.Root);
        Assert.All(snapshot.Changes, x => Assert.False(x.IsStaged));
        Assert.Equal("new file", await File.ReadAllTextAsync(fixture.File("note[1] λ.txt")));
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.UnstageAsync(fixture.Root, null);
        Assert.True(File.Exists(fixture.File("note1 λ.txt")));
    }

    [Fact]
    public async Task CommitOnlyIncludesStagedContentAndUnstagePreservesLaterEdits()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await File.WriteAllTextAsync(fixture.File("file.cs"), "staged content\n");
        var snapshot = await fixture.Service.LoadAsync(fixture.Root);
        await fixture.Service.StageAsync(fixture.Root, snapshot.Changes.Single());
        await File.WriteAllTextAsync(fixture.File("file.cs"), "later buffer content\n");
        await fixture.Service.CommitAsync(fixture.Root, "Only staged content\n\nSecond paragraph");
        Assert.Equal("staged content", (await fixture.RunAsync("show", "HEAD:file.cs")).Trim());
        snapshot = await fixture.Service.LoadAsync(fixture.Root);
        Assert.Single(snapshot.Changes);
        Assert.True(snapshot.Changes[0].IsUnstaged);
        Assert.False(snapshot.Changes[0].IsStaged);
        Assert.Equal("Only staged content", snapshot.History[0].Subject);
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.UnstageAsync(fixture.Root, null);
        Assert.Equal("later buffer content\n", await File.ReadAllTextAsync(fixture.File("file.cs")));
    }

    [Fact]
    public async Task RenamedUnicodeFileCanBeInspectedAndUnstaged()
    {
        using var fixture = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(fixture.File("old λ name.cs"), "class Original { }\n");
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.CommitAsync(fixture.Root, "Initial");
        await fixture.RunAsync("mv", "old λ name.cs", "new λ name.cs");
        var snapshot = await fixture.Service.LoadAsync(fixture.Root);
        var rename = Assert.Single(snapshot.Changes);
        Assert.Equal("old λ name.cs", rename.OriginalPath);
        Assert.Equal("new λ name.cs", rename.Path);
        var diff = await fixture.Service.GetDiffAsync(fixture.Root, rename, true);
        Assert.Contains("rename from old λ name.cs", diff.Text);
        await fixture.Service.UnstageAsync(fixture.Root, rename);
        Assert.True(File.Exists(fixture.File("new λ name.cs")));
        Assert.False(File.Exists(fixture.File("old λ name.cs")));
        Assert.All((await fixture.Service.LoadAsync(fixture.Root)).Changes, x => Assert.False(x.IsStaged));
    }

    [Fact]
    public async Task BranchSwitchRejectsDirtyFilesWithoutDiscardingThem()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await fixture.Service.SwitchBranchAsync(fixture.Root, "feature/test", create: true);
        await File.WriteAllTextAsync(fixture.File("file.cs"), "keep this change");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SwitchBranchAsync(fixture.Root, "main"));
        Assert.Contains("Commit or stash", error.Message);
        Assert.Equal("keep this change", await File.ReadAllTextAsync(fixture.File("file.cs")));
        Assert.Equal("feature/test", (await fixture.Service.LoadAsync(fixture.Root)).Branch);
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.CommitAsync(fixture.Root, "Retain change");
        await fixture.Service.SwitchBranchAsync(fixture.Root, "main");
        Assert.Equal("original\n", await File.ReadAllTextAsync(fixture.File("file.cs")));
    }

    [Fact]
    public async Task UnrelatedUntrackedFilesDoNotBlockSwitchMergeOrPull()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        var remote = fixture.File("../remote.git");
        await fixture.RunAsync("init", "--bare", remote);
        await fixture.RunAsync("remote", "add", "origin", remote);
        await fixture.RunAsync("push", "--set-upstream", "origin", "main");
        await File.WriteAllTextAsync(fixture.File("scratch.txt"), "mine");
        await fixture.Service.SwitchBranchAsync(fixture.Root, "feature", create: true);
        await fixture.RunAsync("commit", "--allow-empty", "-m", "Feature");
        await fixture.Service.SwitchBranchAsync(fixture.Root, "main");
        await fixture.Service.PullAsync(fixture.Root);
        await fixture.Service.MergeAsync(fixture.Root, "feature");
        Assert.Equal("mine", await File.ReadAllTextAsync(fixture.File("scratch.txt")));
    }

    [Fact]
    public async Task UntrackedFileThatWouldBeOverwrittenSurfacesGitsOwnError()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        var remote = fixture.File("../remote.git");
        await fixture.RunAsync("init", "--bare", remote);
        await fixture.RunAsync("remote", "add", "origin", remote);
        await fixture.RunAsync("push", "--set-upstream", "origin", "main");
        await fixture.RunAsync("switch", "-c", "feature");
        await File.WriteAllTextAsync(fixture.File("collide.txt"), "theirs");
        await fixture.RunAsync("add", "collide.txt");
        await fixture.RunAsync("commit", "-m", "Add collide");
        await fixture.RunAsync("push", "origin", "feature:main");
        await fixture.RunAsync("switch", "main");
        await fixture.RunAsync("fetch");
        await File.WriteAllTextAsync(fixture.File("collide.txt"), "mine");
        Func<Task<string>>[] attempts = [() => fixture.Service.SwitchBranchAsync(fixture.Root, "feature"), () => fixture.Service.MergeAsync(fixture.Root, "feature"), () => fixture.Service.PullAsync(fixture.Root)];
        foreach (var attempt in attempts)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(attempt);
            Assert.Contains("untracked working tree files would be overwritten", error.Message);
            Assert.Contains("collide.txt", error.Message);
            Assert.DoesNotContain("Commit or stash", error.Message);
        }
        Assert.Equal("mine", await File.ReadAllTextAsync(fixture.File("collide.txt")));
        Assert.Equal("main", (await fixture.Service.LoadAsync(fixture.Root)).Branch);
    }

    [Fact]
    public async Task BlameOfAPathOutsideHeadReportsGitsMessageNotABrokenPipe()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        // Larger than a pipe buffer, so the write is still in progress when Git gives up without reading it.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.BlameAsync(fixture.Root, "unsaved.cs", new string('x', 1024 * 1024)));
        Assert.Contains("no such path", error.Message);
    }

    [Fact]
    public async Task ViewModelAbortsStageWhenSavingFailsAndShowsDiffWithoutMutation()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await File.WriteAllTextAsync(fixture.File("file.cs"), "pending changes\n");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop(), _ => Task.FromResult(false));
        await model.SetWorkspaceAsync(fixture.Root);
        await model.StageAllCommand.ExecuteAsync(null);
        Assert.Contains("could not be saved", model.Error);
        Assert.All((await fixture.Service.LoadAsync(fixture.Root)).Changes, x => Assert.False(x.IsStaged));
        GitDiff? opened = null;
        model.DiffRequested += diff => opened = diff;
        await model.ViewWorkingDiffCommand.ExecuteAsync(model.Unstaged.Single());
        Assert.NotNull(opened);
        Assert.Contains("+pending changes", opened.Text);
        Assert.Equal("original\n", opened.Before);
        Assert.Equal("pending changes\n", opened.After);
        Assert.Equal("Working tree", opened.NewLabel);
        Assert.Same(opened, model.CurrentDiff);
        Assert.Equal(model.Unstaged.Single(), model.SelectedUnstaged);
        Assert.Equal(GitViewModel.ChangesTab, model.SelectedTab);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task StagedWorkingNewAndDeletedDiffsCarryBothFileVersions()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await File.WriteAllTextAsync(fixture.File("gone.cs"), "remove me\n");
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.CommitAsync(fixture.Root, "Add a file to delete");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "staged\n");
        await fixture.RunAsync("add", "file.cs");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "working\n");
        await File.WriteAllTextAsync(fixture.File("new λ.txt"), "brand new\n");
        File.Delete(fixture.File("gone.cs"));
        await File.WriteAllBytesAsync(fixture.File("blob.bin"), [1, 0, 2, 0]);
        var changes = (await fixture.Service.LoadAsync(fixture.Root)).Changes;

        var file = changes.Single(x => x.Path == "file.cs");
        var staged = await fixture.Service.GetDiffAsync(fixture.Root, file, staged: true);
        Assert.Equal(("original\n", "staged\n"), (staged.Before, staged.After));
        Assert.Equal(("Last commit (HEAD)", "Staged"), (staged.OldLabel, staged.NewLabel));
        var working = await fixture.Service.GetDiffAsync(fixture.Root, file, staged: false);
        Assert.Equal(("staged\n", "working\n"), (working.Before, working.After));
        Assert.Equal("Staged", working.OldLabel);

        var added = await fixture.Service.GetDiffAsync(fixture.Root, changes.Single(x => x.Path == "new λ.txt"), staged: false);
        Assert.Null(added.Before);
        Assert.Equal("brand new\n", added.After);
        Assert.Equal("N", changes.Single(x => x.Path == "new λ.txt").Letter);

        var deleted = await fixture.Service.GetDiffAsync(fixture.Root, changes.Single(x => x.Path == "gone.cs"), staged: false);
        Assert.Equal("remove me\n", deleted.Before);
        Assert.Null(deleted.After);

        var binary = await fixture.Service.GetDiffAsync(fixture.Root, changes.Single(x => x.Path == "blob.bin"), staged: false);
        Assert.Contains("Binary", binary.Message);
        Assert.False(binary.HasVersions);
    }

    [Fact]
    public async Task HistoryCarriesDecorationsAndCommitDetailsListFilesWithBothVersions()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await File.WriteAllTextAsync(fixture.File("file.cs"), "original\nsecond line\n");
        await File.WriteAllTextAsync(fixture.File("added λ.txt"), "hello\n");
        await File.WriteAllBytesAsync(fixture.File("image.bin"), [0, 1, 2, 3]);
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.CommitAsync(fixture.Root, "Second commit\n\nExplains the change.");
        await fixture.RunAsync("tag", "v1.0");
        await fixture.RunAsync("mv", "added λ.txt", "renamed λ.txt");
        await fixture.Service.CommitAsync(fixture.Root, "Rename");

        var history = (await fixture.Service.LoadAsync(fixture.Root)).History;
        Assert.Equal(new[] { "Rename", "Second commit", "Initial commit" }, history.Select(x => x.Subject));
        Assert.Contains(history[0].RefList, x => x is { Name: "main", IsHead: true });
        Assert.Contains(history[1].RefList, x => x is { Name: "v1.0", IsTag: true });
        Assert.All(history, x => Assert.False(x.IsMerge));
        Assert.Equal(2, (await fixture.Service.LoadHistoryAsync(fixture.Root, 1, 5)).Count);

        var second = await fixture.Service.GetCommitDetailsAsync(fixture.Root, history[1].Id);
        Assert.Equal(("Second commit", "Explains the change."), (second.Subject, second.Body));
        Assert.Equal(history[2].Id, Assert.Single(second.Parents));
        var modified = second.Files.Single(x => x.Path == "file.cs");
        Assert.Equal<(char, int?, int?)>(('M', 1, 0), (modified.Status, modified.Added, modified.Deleted));
        Assert.Equal('A', second.Files.Single(x => x.Path == "added λ.txt").Status);
        Assert.True(second.Files.Single(x => x.Path == "image.bin").IsBinary);
        var diff = await fixture.Service.GetCommitFileDiffAsync(fixture.Root, second, modified);
        Assert.Equal(("original\n", "original\nsecond line\n"), (diff.Before, diff.After));
        var binary = await fixture.Service.GetCommitFileDiffAsync(fixture.Root, second, second.Files.Single(x => x.Path == "image.bin"));
        Assert.Contains("Binary", binary.Message);

        var rename = Assert.Single((await fixture.Service.GetCommitDetailsAsync(fixture.Root, history[0].Id)).Files);
        Assert.Equal(('R', "added λ.txt", "renamed λ.txt"), (rename.Status, rename.OriginalPath, rename.Path));
        Assert.Equal<(int?, int?)>((0, 0), (rename.Added, rename.Deleted));

        var root = await fixture.Service.GetCommitDetailsAsync(fixture.Root, history[2].Id);
        Assert.Empty(root.Parents);
        var first = Assert.Single(root.Files);
        var rootDiff = await fixture.Service.GetCommitFileDiffAsync(fixture.Root, root, first);
        Assert.Null(rootDiff.Before);
        Assert.Equal("original\n", rootDiff.After);
    }

    [Fact]
    public async Task ViewModelPagesFiltersAndLoadsSelectedCommitsAndChanges()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        for (var index = 1; index <= CommitHistoryViewModel.PageSize + 2; index++)
            await fixture.RunAsync("commit", "--allow-empty", "--quiet", "-m", $"Empty commit {index}");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "changed\n");
        await File.WriteAllTextAsync(fixture.File("staged.cs"), "staged\n");
        await fixture.RunAsync("add", "staged.cs");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        Assert.Equal(CommitHistoryViewModel.PageSize, model.CommitHistory.History.Count);
        Assert.True(model.CommitHistory.HasMoreHistory);
        await model.CommitHistory.LoadMoreHistoryCommand.ExecuteAsync(null);
        Assert.Equal(CommitHistoryViewModel.PageSize + 3, model.CommitHistory.History.Count);
        Assert.False(model.CommitHistory.HasMoreHistory);
        Assert.Equal(model.CommitHistory.History.Count, model.CommitHistory.VisibleHistory.Count);

        model.CommitHistory.HistoryFilter = "commit 5";
        Assert.Equal(new[] { "Empty commit 52", "Empty commit 51", "Empty commit 50", "Empty commit 5" }, model.CommitHistory.VisibleHistory.Select(x => x.Subject));
        model.CommitHistory.HistoryFilter = "no such commit";
        Assert.True(model.CommitHistory.HistoryFilterHasNoMatches);
        model.CommitHistory.ClearHistoryFilterCommand.Execute(null);
        Assert.Equal(model.CommitHistory.History.Count, model.CommitHistory.VisibleHistory.Count);

        model.CommitHistory.SelectedCommit = model.CommitHistory.VisibleHistory[^1];
        await model.WhenLoadedAsync();
        Assert.Equal("Initial commit", model.CommitHistory.CommitDetails?.Subject);
        Assert.Equal("file.cs", Assert.Single(model.CommitHistory.CommitFiles).Path);
        Assert.Equal("original\n", model.CommitHistory.CommitDiff?.After);

        model.SelectedStaged = model.Staged.Single();
        await model.WhenLoadedAsync();
        Assert.Equal("staged\n", model.CurrentDiff?.After);
        model.SelectedUnstaged = model.Unstaged.Single(x => x.Path == "file.cs");
        Assert.Null(model.SelectedStaged);
        await model.WhenLoadedAsync();
        Assert.Equal(("original\n", "changed\n"), (model.CurrentDiff?.Before, model.CurrentDiff?.After));

        // Staging keeps the reader on the same file, now in the staged list, with its diff reloaded.
        await model.StageFileCommand.ExecuteAsync(model.SelectedUnstaged);
        await model.WhenLoadedAsync();
        Assert.Equal("file.cs", model.SelectedStaged?.Path);
        Assert.Equal("Staged", model.CurrentDiff?.NewLabel);
        Assert.Equal("Initial commit", model.CommitHistory.CommitDetails?.Subject);
    }

    [Fact]
    public async Task CommitOpenedFromBlameOutsideTheLoadedHistorySurvivesARefresh()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        var initial = (await fixture.RunAsync("rev-parse", "HEAD")).Trim();
        for (var index = 1; index <= CommitHistoryViewModel.PageSize + 2; index++)
            await fixture.RunAsync("commit", "--allow-empty", "--quiet", "-m", $"Empty commit {index}");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        Assert.DoesNotContain(model.CommitHistory.History, commit => commit.Id == initial);

        model.ShowCommit(new BlameLine(initial, "WpfStudio test", "wpfstudio-test@example.invalid", DateTimeOffset.UnixEpoch, "Initial commit"));
        await model.WhenLoadedAsync();
        Assert.Equal("Initial commit", model.CommitHistory.CommitDetails?.Subject);

        await model.RefreshCommand.ExecuteAsync(null);
        await model.WhenLoadedAsync();
        Assert.Equal(initial, model.CommitHistory.SelectedCommit?.Id);
        Assert.Equal("Initial commit", model.CommitHistory.CommitDetails?.Subject);
        Assert.Equal("file.cs", Assert.Single(model.CommitHistory.CommitFiles).Path);

        // A commit that was listed and is no longer on the branch still goes.
        model.CommitHistory.SelectedCommit = model.CommitHistory.VisibleHistory[0];
        await model.WhenLoadedAsync();
        await fixture.RunAsync("switch", "--quiet", "-c", "older", initial);
        await model.RefreshCommand.ExecuteAsync(null);
        await model.WhenLoadedAsync();
        Assert.Null(model.CommitHistory.SelectedCommit);
        Assert.Null(model.CommitHistory.CommitDetails);
    }

    [Fact]
    public async Task ResolverOpensAConflictPreviewsChoicesAndStagesTheResult()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await fixture.RunAsync("switch", "-c", "feature", "--quiet");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "feature\n");
        await fixture.RunAsync("commit", "-am", "Feature", "--quiet");
        await fixture.RunAsync("switch", "main", "--quiet");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "main\n");
        await fixture.RunAsync("commit", "-am", "Main", "--quiet");
        await fixture.Service.MergeAsync(fixture.Root, "feature");
        var saves = 0;
        using var model = new GitViewModel(fixture.Service, new FakeDesktop(), _ =>
        {
            saves++;
            return Task.FromResult(true);
        });
        var reloads = 0;
        model.WorkspaceFilesChanged += () => reloads++;
        await model.SetWorkspaceAsync(fixture.Root);
        var conflicted = Assert.Single(model.Unstaged, change => change.IsConflict);
        var resolver = model.Resolver;
        Assert.False(resolver.IsResolving);
        Assert.True(resolver.ResolveConflictsCommand.CanExecute(conflicted));

        await resolver.ResolveConflictsCommand.ExecuteAsync(conflicted);
        Assert.Equal("", model.Error);
        Assert.Equal(1, saves);
        Assert.True(resolver.IsResolving);
        var conflict = Assert.Single(resolver.Conflicts);
        Assert.Equal("file.cs · 0 of 1 resolved", resolver.ResolverHeading);
        Assert.Contains("<<<<<<<", resolver.ResolvedPreview);
        Assert.False(resolver.ApplyResolutionCommand.CanExecute(null));

        resolver.ChooseAllCommand.Execute(ConflictChoice.Incoming);
        Assert.Equal(ConflictChoice.Incoming, conflict.Choice);
        Assert.Equal("file.cs · 1 of 1 resolved", resolver.ResolverHeading);
        Assert.Equal("feature\n", resolver.ResolvedPreview.ReplaceLineEndings("\n"));
        Assert.True(resolver.ApplyResolutionCommand.CanExecute(null));

        await resolver.ApplyResolutionCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.False(resolver.IsResolving);
        Assert.Empty(resolver.Conflicts);
        Assert.Equal("", resolver.ResolvedPreview);
        Assert.Equal(1, reloads);
        Assert.Equal("feature\n", (await File.ReadAllTextAsync(fixture.File("file.cs"))).ReplaceLineEndings("\n"));
        Assert.DoesNotContain(model.Staged.Concat(model.Unstaged), change => change.IsConflict);
        Assert.Contains(model.Staged, change => change.Path == "file.cs");
    }

    [Fact]
    public async Task ResolverClosesWhenARefreshNoLongerListsItsFileAsConflicted()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await fixture.RunAsync("switch", "-c", "feature", "--quiet");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "feature\n");
        await fixture.RunAsync("commit", "-am", "Feature", "--quiet");
        await fixture.RunAsync("switch", "main", "--quiet");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "main\n");
        await fixture.RunAsync("commit", "-am", "Main", "--quiet");
        await fixture.Service.MergeAsync(fixture.Root, "feature");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        await model.Resolver.ResolveConflictsCommand.ExecuteAsync(Assert.Single(model.Unstaged, change => change.IsConflict));
        Assert.True(model.Resolver.IsResolving);

        await fixture.RunAsync("merge", "--abort");
        await model.RefreshCommand.ExecuteAsync(null);

        Assert.False(model.Resolver.IsResolving);
        Assert.Empty(model.Resolver.Conflicts);
    }

    [Fact]
    public async Task SignInRetryKeepsWhatTheFailedActionAskedFor()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        var remote = fixture.File("../remote.git");
        await fixture.RunAsync("init", "--bare", remote);
        await fixture.RunAsync("remote", "add", "origin", remote);
        await fixture.RunAsync("push", "--set-upstream", "origin", "main");
        // This URL fails as a rejected sign-in would; the retry goes to the real remote.
        const string rejecting = "ssh://git@example.invalid/remote.git";
        await fixture.RunAsync("config", "core.sshCommand", "echo 'Permission denied (publickey)' >&2; exit 255 #");
        await fixture.RunAsync("remote", "set-url", "origin", rejecting);
        var saves = 0;
        using var model = new GitViewModel(fixture.Service, new FakeDesktop(), _ =>
        {
            saves++;
            return Task.FromResult(true);
        });
        var reloads = 0;
        model.WorkspaceFilesChanged += () => reloads++;
        await model.SetWorkspaceAsync(fixture.Root);

        await model.FetchCommand.ExecuteAsync(null);
        Assert.True(model.CanSignIn, model.Error);
        await fixture.RunAsync("remote", "set-url", "origin", remote);
        await model.SignInAndRetryCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Equal((0, 0), (saves, reloads));

        await fixture.RunAsync("remote", "set-url", "origin", rejecting);
        await model.PullCommand.ExecuteAsync(null);
        Assert.True(model.CanSignIn, model.Error);
        Assert.Equal((1, 0), (saves, reloads));
        await fixture.RunAsync("remote", "set-url", "origin", remote);
        await model.SignInAndRetryCommand.ExecuteAsync(null);
        Assert.Equal("", model.Error);
        Assert.Equal((2, 1), (saves, reloads));
    }

    [Fact]
    public async Task LocalRemoteFetchPullAndPushRespectFastForwardAndDirtyProtection()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        var remote = fixture.File("../remote.git");
        await fixture.RunAsync("init", "--bare", remote);
        await fixture.RunAsync("remote", "add", "origin", remote);
        await fixture.RunAsync("push", "--set-upstream", "origin", "main");
        await fixture.Service.FetchAsync(fixture.Root);
        await fixture.Service.PullAsync(fixture.Root);
        Assert.Contains("origin/main", (await fixture.Service.LoadAsync(fixture.Root)).Tracking);
        await File.WriteAllTextAsync(fixture.File("file.cs"), "new version\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.PullAsync(fixture.Root));
        await fixture.Service.StageAsync(fixture.Root, null);
        await fixture.Service.CommitAsync(fixture.Root, "Second version");
        await fixture.Service.PushAsync(fixture.Root);
        Assert.Equal((await fixture.RunAsync("rev-parse", "HEAD")).Trim(), (await fixture.RunAsync("rev-parse", "origin/main")).Trim());
    }

    [Fact]
    public async Task TrackingAndRemoteFollowTheUpstreamOnlyOnceTheBranchHasACommit()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await fixture.RunAsync("remote", "add", "origin", "https://github.com/example/origin.git");
        await fixture.RunAsync("remote", "add", "fork", "https://gitlab.com/example/fork.git");
        await fixture.RunAsync("update-ref", "refs/remotes/fork/main", "HEAD");

        // An unborn branch's upstream already resolves, but there is nothing to count against it yet.
        await fixture.RunAsync("switch", "--quiet", "--orphan", "fresh");
        await fixture.RunAsync("config", "branch.fresh.remote", "fork");
        await fixture.RunAsync("config", "branch.fresh.merge", "refs/heads/main");
        var unborn = await fixture.Service.LoadAsync(fixture.Root);
        Assert.Equal<(string, string?, string)>(("fresh", null, "No commits yet"), (unborn.Branch, unborn.Upstream, unborn.Tracking));
        Assert.Empty(unborn.History);
        Assert.Equal("https://github.com/example/origin", unborn.Remote?.WebUrl);

        await fixture.RunAsync("switch", "--quiet", "main");
        await fixture.RunAsync("config", "branch.main.remote", "fork");
        await fixture.RunAsync("config", "branch.main.merge", "refs/heads/main");
        await fixture.RunAsync("commit", "--allow-empty", "--quiet", "-m", "Ahead");
        var tracked = await fixture.Service.LoadAsync(fixture.Root);
        Assert.Equal(("fork/main", "fork/main · 1 ahead · 0 behind"), (tracked.Upstream, tracked.Tracking));
        Assert.Equal("https://gitlab.com/example/fork", tracked.Remote?.WebUrl);
        Assert.Equal(new[] { "Ahead", "Initial commit" }, tracked.History.Select(x => x.Subject));
    }

    [Fact]
    public async Task RefreshNamesEachOperationInProgress()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await fixture.RunAsync("switch", "--quiet", "-c", "feature");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "feature\n");
        await fixture.RunAsync("commit", "--quiet", "-am", "Feature");
        await fixture.RunAsync("switch", "--quiet", "main");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "main\n");
        await fixture.RunAsync("commit", "--quiet", "-am", "Main");
        await File.WriteAllTextAsync(fixture.File("file.cs"), "later\n");
        await fixture.RunAsync("commit", "--quiet", "-am", "Later");
        Assert.Equal(GitOperation.None, (await fixture.Service.LoadAsync(fixture.Root)).Operation);

        // Each stops on a conflict in file.cs, and aborting it leaves main clean for the next.
        (string[] Start, GitOperation Expected)[] operations =
        [
            (["merge", "feature"], GitOperation.Merge),
            (["rebase", "feature"], GitOperation.Rebase),
            (["cherry-pick", "feature"], GitOperation.CherryPick),
            (["revert", "--no-edit", "HEAD~1"], GitOperation.Revert)
        ];
        foreach (var (start, expected) in operations)
        {
            await fixture.ConflictAsync(start);
            Assert.Equal(expected, (await fixture.Service.LoadAsync(fixture.Root)).Operation);
            await fixture.Service.AbortOperationAsync(fixture.Root);
            Assert.Equal(GitOperation.None, (await fixture.Service.LoadAsync(fixture.Root)).Operation);
        }
    }

    [Fact]
    public async Task MissingRepoAndCancellationHaveHelpfulBoundedOutcomes()
    {
        var service = new GitService();
        Assert.Null((await service.LoadAsync(null)).Root);
        using var fixture = await Fixture.CreateAsync();
        Assert.Contains("not in a Git", (await service.LoadAsync(fixture.Container)).Message);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.LoadAsync(fixture.Root, cancelled.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StageAsync(fixture.Root, new("../outside.cs", null, '?', '?')));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingACommitEndsItsHookAndFreesThePane(bool paneButton)
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await File.WriteAllTextAsync(fixture.File(".git/hooks/pre-commit"), "#!/bin/sh\ntouch .git/hook-started\ncd /\nsleep 120\n");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        await File.WriteAllTextAsync(fixture.File("file.cs"), "changed\n");
        await model.RefreshCommand.ExecuteAsync(null);
        await model.StageAllCommand.ExecuteAsync(null);
        model.CommitMessage = "Never lands";

        var commit = model.CommitCommand.ExecuteAsync(null);
        using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (!File.Exists(fixture.File(".git/hook-started"))) await Task.Delay(50, patience.Token);

        // The operations exclude each other, and ExecuteAsync skips CanExecute, so this reaches the gate itself.
        Assert.True(model.IsBusy);
        Assert.False(model.RefreshCommand.CanExecute(null));
        var before = model.Status;
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(before, model.Status);
        Assert.False(commit.IsCompleted);

        if (paneButton) model.CancelCommand.Execute(null); else model.CommitCancelCommand.Execute(null);
        await commit.WaitAsync(TimeSpan.FromMinutes(1));

        Assert.False(model.IsBusy);
        Assert.Contains("cancelled", model.Status);
        Assert.Equal("Never lands", model.CommitMessage);
        Assert.True(commit.IsCompletedSuccessfully);
        Assert.Empty(model.Error);
    }

    [Fact]
    public async Task ChangingWorkspaceCancelsARunningOperationThenRefreshes()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        await File.WriteAllTextAsync(fixture.File(".git/hooks/pre-commit"), "#!/bin/sh\ntouch .git/hook-started\ncd /\nsleep 120\n");
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        await File.WriteAllTextAsync(fixture.File("file.cs"), "changed\n");
        await model.RefreshCommand.ExecuteAsync(null);
        await model.StageAllCommand.ExecuteAsync(null);
        model.CommitMessage = "Never lands";
        var commit = model.CommitCommand.ExecuteAsync(null);
        using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (!File.Exists(fixture.File(".git/hook-started"))) await Task.Delay(50, patience.Token);

        await model.SetWorkspaceAsync(fixture.Root).WaitAsync(TimeSpan.FromMinutes(1));

        Assert.True(commit.IsCompletedSuccessfully);
        Assert.False(model.IsBusy);
        Assert.Equal(fixture.Root, model.RepositoryRoot, ignoreCase: true);
    }

    [Fact]
    public async Task SuccessfulWorkingFileOperationsNotifyTheWorkspaceButFailuresDoNot()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        var changed = 0;
        model.WorkspaceFilesChanged += () => changed++;
        model.NewBranchName = "feature/notifications";
        await model.CreateBranchCommand.ExecuteAsync(null);
        Assert.Equal(1, changed);
        model.SelectedBranch = "main";
        await model.SwitchBranchCommand.ExecuteAsync(null);
        Assert.Equal(2, changed);
        var remote = fixture.File("../notification-remote.git");
        await fixture.RunAsync("init", "--bare", remote);
        await fixture.RunAsync("remote", "add", "origin", remote);
        await fixture.RunAsync("push", "--set-upstream", "origin", "main");
        await model.PullCommand.ExecuteAsync(null);
        Assert.Equal(3, changed);
        await model.FetchCommand.ExecuteAsync(null);
        Assert.Equal(3, changed);
        await File.WriteAllTextAsync(fixture.File("file.cs"), "uncommitted\n");
        model.SelectedBranch = "feature/notifications";
        await model.SwitchBranchCommand.ExecuteAsync(null);
        Assert.Equal(3, changed);
        Assert.NotEmpty(model.Error);
        await model.StageAllCommand.ExecuteAsync(null);
        Assert.Equal(3, changed);
    }

    [Fact]
    public Task RevertingFromTheChangePopupRestoresTheCommittedText()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    using var fixture = await Fixture.CreateAsync();
                    await fixture.InitialCommitAsync();
                    await using var workspace = new WorkspaceClient();
                    var state = new DocumentState(fixture.File("file.cs"), "edited\n");
                    using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new UiDispatcher(dispatcher), _ => { });
                    var editor = new EditorSurface { ViewModel = model };
                    var computed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    model.GitChanged += () =>
                    {
                        if (model.LineChanges.Count > 0) computed.TrySetResult();
                    };
                    await model.RefreshGitAsync(fixture.Service);
                    await computed.Task.WaitAsync(TimeSpan.FromSeconds(30));

                    var card = editor.CreateChangeCard(Assert.Single(model.LineChanges));
                    Assert.Equal("Changed since the last commit", card.Heading);
                    Assert.Equal("original", card.CommittedText);
                    card.RevertCommand.Execute(null);

                    Assert.Equal("original\n", state.Content);
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    [Fact]
    public async Task BranchActionsCloseTheBranchPicker()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);

        model.IsBranchPickerOpen = true;
        model.NewBranchName = "feature/picker";
        await model.CreateBranchCommand.ExecuteAsync(null);
        Assert.False(model.IsBranchPickerOpen);

        model.IsBranchPickerOpen = true;
        model.SelectedBranch = "main";
        await model.SwitchBranchCommand.ExecuteAsync(null);
        Assert.False(model.IsBranchPickerOpen);

        model.IsBranchPickerOpen = true;
        model.MergeSource = "feature/picker";
        await model.MergeBranchCommand.ExecuteAsync(null);
        Assert.False(model.IsBranchPickerOpen);
    }

    [Fact]
    public async Task WorkspaceSwitchCancelsPendingActionsAndDisablesOldRepositoryCommands()
    {
        using var first = await Fixture.CreateAsync();
        using var second = await Fixture.CreateAsync();
        await first.InitialCommitAsync();
        await second.InitialCommitAsync();
        await File.WriteAllTextAsync(first.File("file.cs"), "keep first workspace intact\n");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new GitViewModel(first.Service, new FakeDesktop(), async token =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return true;
        });
        await model.SetWorkspaceAsync(first.Root);
        var stage = model.StageAllCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var switching = model.SetWorkspaceAsync(second.Root);
        Assert.False(model.StageAllCommand.CanExecute(null));
        Assert.False(model.CommitCommand.CanExecute(null));
        await switching;
        await stage;
        Assert.Equal(second.Root, model.RepositoryRoot, ignoreCase: true);
        Assert.Empty(model.Unstaged);
        Assert.Empty(model.Staged);
        Assert.All((await first.Service.LoadAsync(first.Root)).Changes, change => Assert.False(change.IsStaged));
    }

    [Fact]
    public async Task AFailedWorkspaceSwitchDoesNotLeaveGitDisabled()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.InitialCommitAsync();
        using var model = new GitViewModel(fixture.Service, new FakeDesktop());
        await model.SetWorkspaceAsync(fixture.Root);
        Assert.True(model.RefreshCommand.CanExecute(null));
        var fail = true;
        model.PropertyChanged += (_, args) =>
        {
            if (fail && args.PropertyName == nameof(GitViewModel.Branch))
            {
                fail = false;
                throw new InvalidOperationException("Subscriber failed");
            }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SetWorkspaceAsync(fixture.Root));
        Assert.True(model.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public async Task CommitOutputCannotExposeCredentialsEmbeddedInItsSubject()
    {
        using var fixture = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(fixture.File("file.cs"), "example\n");
        await fixture.Service.StageAsync(fixture.Root, null);
        var output = await fixture.Service.CommitAsync(fixture.Root, "Test https://user:private-password@example.invalid/repo.git");
        Assert.DoesNotContain("private-password", output);
        Assert.DoesNotContain("user:", output);
        Assert.Contains("example.invalid/repo.git", output);
    }

    [Theory]
    [InlineData("fatal: https://alice:password%40secret@github.com/org/repo.git", "fatal: https://[redacted]@github.com/org/repo.git")]
    [InlineData("https://github_pat_privateToken@github.com/org/repo.git", "https://[redacted]@github.com/org/repo.git")]
    [InlineData("https://host/repo.git?access_token=secret&branch=main", "https://host/repo.git?access_token=[redacted]&branch=main")]
    [InlineData("Authorization: Bearer secret-token", "Authorization: Bearer [redacted]")]
    [InlineData("git@github.com:org/repo.git", "git@github.com:org/repo.git")]
    public void ProcessDiagnosticsRedactCredentialsAndKeepRepositoryLocations(string input, string expected)
        => Assert.Equal(expected, GitDiagnosticSanitizer.Redact(input));

    internal sealed class Fixture : IDisposable
    {
        public string Container { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-GitTests-" + Guid.NewGuid().ToString("N"));
        public string Root => Path.Combine(Container, "repository with spaces");
        public GitService Service { get; } = new();
        public string File(string name) => Path.GetFullPath(Path.Combine(Root, name));

        public static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            Directory.CreateDirectory(fixture.Root);
            await fixture.RunAsync("init", "--initial-branch=main");
            await fixture.RunAsync("config", "user.name", "WpfStudio test");
            await fixture.RunAsync("config", "user.email", "wpfstudio-test@example.invalid");
            await fixture.RunAsync("config", "commit.gpgsign", "false");
            await fixture.RunAsync("config", "core.autocrlf", "false");
            return fixture;
        }

        public async Task InitialCommitAsync()
        {
            await System.IO.File.WriteAllTextAsync(File("file.cs"), "original\n");
            await Service.StageAsync(Root, null);
            await Service.CommitAsync(Root, "Initial commit");
        }

        public async Task<string> RunAsync(params string[] arguments)
        {
            var (exitCode, output, error) = await StartAsync(arguments);
            Assert.True(exitCode == 0, error);
            return output;
        }

        /// <summary>Runs a command that stops on a conflict, which Git reports with a failing exit code.</summary>
        public async Task ConflictAsync(params string[] arguments)
        {
            var (exitCode, output, error) = await StartAsync(arguments);
            Assert.True(exitCode != 0, $"Expected a conflict.\n{output}\n{error}");
        }

        private async Task<(int ExitCode, string Output, string Error)> StartAsync(string[] arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, await output, await error);
        }

        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Container, "*", SearchOption.AllDirectories))
                System.IO.File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Container, recursive: true);
        }
    }
}
