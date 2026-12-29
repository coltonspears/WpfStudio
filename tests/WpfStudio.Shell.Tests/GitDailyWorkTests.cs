using System.Diagnostics;
using WpfStudio.App.Features.Git;
using WpfStudio.Core.Git;

namespace WpfStudio.Shell.Tests;

public sealed partial class GitDailyWorkTests
{
    [Fact]
    public async Task DiscardPlanRestoresTrackedFilesAndUnstagesNewOnes()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("keep.txt"), "keep\n");
        await f.RunAsync("add", "keep.txt");
        await f.RunAsync("commit", "-q", "-m", "keep");
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\nmore\n");           // modified, unstaged
        await File.WriteAllTextAsync(f.File("staged new.txt"), "new\n");               // added
        await f.RunAsync("add", "staged new.txt");
        await File.WriteAllTextAsync(f.File("untracked λ.txt"), "u\n");                 // untracked
        File.Delete(f.File("keep.txt"));                                                // deleted
        var snapshot = await f.Service.LoadAsync(f.Root);
        var plan = GitDiscardPlan.Create(snapshot.Changes.Select(c => (c, true)), hasHead: true);
        var text = await f.Service.DescribeDiscardAsync(f.Root, plan, true, "the Recycle Bin");
        Assert.Contains("the Recycle Bin", text);
        foreach (var path in plan.Recycle) File.Delete(f.File(path));
        await f.Service.DiscardAsync(f.Root, plan);
        Assert.Empty((await f.Service.LoadAsync(f.Root)).Changes);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Equal("keep\n", await File.ReadAllTextAsync(f.File("keep.txt")));
        Assert.False(File.Exists(f.File("staged new.txt")));
    }

    [Fact]
    public async Task DiscardOfUnstagedPartKeepsStagedVersion()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "staged\n");
        await f.RunAsync("add", "file.cs");
        await File.WriteAllTextAsync(f.File("file.cs"), "staged and more\n");
        var change = (await f.Service.LoadAsync(f.Root)).Changes.Single();
        var plan = GitDiscardPlan.Create([(change, false)], true);
        await f.Service.DiscardAsync(f.Root, plan);
        Assert.Equal("staged\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.True((await f.Service.LoadAsync(f.Root)).Changes.Single().IsStaged);
    }

    [Fact]
    public async Task LinesStageUnstageAndDiscard()
    {
        using var f = await Fixture.CreateAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n");
        await f.RunAsync("add", "file.cs");
        await f.RunAsync("commit", "-q", "-m", "init");
        await File.WriteAllTextAsync(f.File("file.cs"), "A\nb\nc\nd\ne\nf\ng\nh\ni\nJ\n");
        var change = (await f.Service.LoadAsync(f.Root)).Changes.Single();
        // Stage only the first change: old line 1 removed, new line 1 added.
        await f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([1], [1]), staged: false, discard: false);
        Assert.Equal("A\nb\nc\nd\ne\nf\ng\nh\ni\nj\n", await f.RunAsync("show", ":file.cs"));
        // Discard the second change from the working file.
        change = (await f.Service.LoadAsync(f.Root)).Changes.Single();
        await f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([10], [10]), staged: false, discard: true);
        Assert.Equal("A\nb\nc\nd\ne\nf\ng\nh\ni\nj\n", await File.ReadAllTextAsync(f.File("file.cs")));
        // Unstage the staged change.
        change = (await f.Service.LoadAsync(f.Root)).Changes.Single();
        await f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([1], [1]), staged: true, discard: false);
        Assert.Equal("a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n", await f.RunAsync("show", ":file.cs"));
        // Stale selection (text recorded differs) is refused.
        change = (await f.Service.LoadAsync(f.Root)).Changes.Single();
        var stale = new PatchSelection(new Dictionary<int, string?> { [1] = "zzz" }, new Dictionary<int, string?>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.ApplyLinesAsync(f.Root, change, stale, false, false));
    }

    [Fact]
    public async Task LinesOfUntrackedFileStageOnlyTheChosenLines()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("new.txt"), "one\ntwo\nthree\n");
        var change = (await f.Service.LoadAsync(f.Root)).Changes.Single(c => c.Path == "new.txt");
        Assert.Equal('?', change.IndexStatus);
        await f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([], [1, 3]), false, false);
        Assert.Equal("one\nthree\n", await f.RunAsync("show", ":new.txt"));
        // Discarding lines of an untracked file is refused, and a failed staging leaves it untracked.
        await File.WriteAllTextAsync(f.File("other.txt"), "x\n");
        change = (await f.Service.LoadAsync(f.Root)).Changes.Single(c => c.Path == "other.txt");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.ApplyLinesAsync(f.Root, change, PatchSelection.Of([], [5]), false, false));
        Assert.Equal('?', (await f.Service.LoadAsync(f.Root)).Changes.Single(c => c.Path == "other.txt").IndexStatus);
    }

    [Fact]
    public async Task AmendUndoAndRecentMessages()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("a.txt"), "a\n");
        await f.RunAsync("add", "a.txt");
        await f.Service.CommitAsync(f.Root, "Add a\n\nBody line", amend: false);
        var last = await f.Service.GetLastCommitAsync(f.Root);
        Assert.NotNull(last);
        Assert.Equal("Add a\n\nBody line", last.Message);
        Assert.Null(last.PushedTo);
        Assert.True(last.HasParent);
        await File.WriteAllTextAsync(f.File("b.txt"), "b\n");
        await f.RunAsync("add", "b.txt");
        Assert.Equal(["a.txt", "b.txt"], (await f.Service.GetAmendedFilesAsync(f.Root, last)).Select(x => x.Path).Order());
        await f.Service.CommitAsync(f.Root, "Add a and b", amend: true);
        Assert.Equal(2, (await f.RunAsync("rev-list", "--count", "HEAD")).Trim() is var n ? int.Parse(n) : 0);
        Assert.Equal(["Add a and b", "Initial commit"], await f.Service.GetRecentMessagesAsync(f.Root, 20));

        var (_, message) = await f.Service.UndoLastCommitAsync(f.Root);
        Assert.Equal("Add a and b", message);
        Assert.Equal("1", (await f.RunAsync("rev-list", "--count", "HEAD")).Trim());
        Assert.All((await f.Service.LoadAsync(f.Root)).Changes, c => Assert.True(c.IsStaged));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.UndoLastCommitAsync(f.Root)); // root commit

        // A pushed commit is reported and refused.
        await f.Service.CommitAsync(f.Root, "Again", amend: false);
        await f.AddRemoteAsync();
        last = await f.Service.GetLastCommitAsync(f.Root);
        Assert.Equal("origin/main", last!.PushedTo);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.UndoLastCommitAsync(f.Root));
        Assert.Empty(await f.Service.GetUnpushedCommitsAsync(f.Root, 30));
    }

    [Fact]
    public async Task FixupFoldsStagedChangesIntoEarlierCommitAndKeepsUnstagedWork()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("a.txt"), "a\n");
        await f.RunAsync("add", "a.txt");
        await f.RunAsync("commit", "-q", "-m", "Add a");
        await File.WriteAllTextAsync(f.File("b.txt"), "b\n");
        await f.RunAsync("add", "b.txt");
        await f.RunAsync("commit", "-q", "-m", "Add b");
        var target = (await f.Service.GetUnpushedCommitsAsync(f.Root, 30)).Single(c => c.Subject == "Add a");
        await File.WriteAllTextAsync(f.File("a.txt"), "a fixed\n");
        await f.RunAsync("add", "a.txt");
        await File.WriteAllTextAsync(f.File("b.txt"), "b unstaged\n");
        await f.Service.FixupAsync(f.Root, target.Id);
        Assert.Equal("Add b\nAdd a\nInitial commit", (await f.RunAsync("log", "--format=%s")).Trim());
        Assert.Equal("a fixed\n", await f.RunAsync("show", "HEAD~1:a.txt"));
        Assert.Equal("b unstaged\n", await File.ReadAllTextAsync(f.File("b.txt")));
        // Fixing up the root commit works too.
        var root = (await f.RunAsync("rev-list", "--max-parents=0", "HEAD")).Trim();
        await File.WriteAllTextAsync(f.File("file.cs"), "root fixed\n");
        await f.RunAsync("add", "file.cs");
        await f.Service.FixupAsync(f.Root, root);
        Assert.Equal("Add b\nAdd a\nInitial commit", (await f.RunAsync("log", "--format=%s")).Trim());
        Assert.Equal("root fixed\n", await f.RunAsync("show", "HEAD~2:file.cs"));
    }

    [Fact]
    public async Task StashListApplyPopAndDrop()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "changed\n");
        await File.WriteAllTextAsync(f.File("new λ.txt"), "new\n");
        await f.Service.StashAsync(f.Root, "My [work]", includeUntracked: true, keepIndex: false);
        Assert.Empty((await f.Service.LoadAsync(f.Root)).Changes);
        var snapshot = await f.Service.LoadAsync(f.Root);
        var stash = Assert.Single(snapshot.Daily.Stashes);
        Assert.Equal("My [work]", stash.Message);
        Assert.Equal("main", stash.Branch);
        Assert.Contains("file.cs", stash.Files);
        Assert.Contains("new λ.txt", stash.Files);
        Assert.Equal("2 files, 1 new", stash.FilesText);
        await f.Service.ApplyStashAsync(f.Root, stash, pop: false);
        Assert.Equal("changed\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.True(File.Exists(f.File("new λ.txt")));
        Assert.Single((await f.Service.LoadAsync(f.Root)).Daily.Stashes);
        // A second stash shifts the numbers: the old selector is refused.
        await f.Service.StashAsync(f.Root, null, includeUntracked: true, keepIndex: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.DropStashAsync(f.Root, stash));
        var stashes = (await f.Service.LoadAsync(f.Root)).Daily.Stashes;
        Assert.Equal(2, stashes.Count);
        await f.Service.DropStashAsync(f.Root, stashes[1]);
        await f.Service.ApplyStashAsync(f.Root, (await f.Service.LoadAsync(f.Root)).Daily.Stashes.Single(), pop: true);
        Assert.Empty((await f.Service.LoadAsync(f.Root)).Daily.Stashes);
        Assert.Equal("changed\n", await File.ReadAllTextAsync(f.File("file.cs")));
        // Keep staged.
        await f.RunAsync("add", "file.cs");
        await f.Service.StashAsync(f.Root, "keep", includeUntracked: false, keepIndex: true);
        Assert.Equal("changed\n", await f.RunAsync("show", ":file.cs"));
    }

    [Fact]
    public async Task StashPopConflictKeepsStash()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("file.cs"), "stashed\n");
        await f.Service.StashAsync(f.Root, null, false, false);
        await File.WriteAllTextAsync(f.File("file.cs"), "committed\n");
        await f.RunAsync("commit", "-q", "-am", "conflicting");
        var stash = (await f.Service.LoadAsync(f.Root)).Daily.Stashes.Single();
        var output = await f.Service.ApplyStashAsync(f.Root, stash, pop: true);
        Assert.Contains("conflicts", output);
        Assert.Single((await f.Service.LoadAsync(f.Root)).Daily.Stashes);
        Assert.Contains((await f.Service.LoadAsync(f.Root)).Changes, c => c.IsConflict);
    }

    [Fact]
    public async Task BranchesTagsTrackingAndUpstream()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.AddRemoteAsync();
        await f.Service.CreateTagAsync(f.Root, "v1.0", (await f.RunAsync("rev-parse", "HEAD")).Trim(), "First release");
        await f.Service.CreateTagAsync(f.Root, "light", (await f.RunAsync("rev-parse", "HEAD")).Trim(), null);
        Assert.Equal("tag", (await f.RunAsync("cat-file", "-t", "v1.0")).Trim());
        Assert.Equal("commit", (await f.RunAsync("cat-file", "-t", "light")).Trim());
        await f.Service.CreateBranchAsync(f.Root, "feature/x", "v1.0", switchTo: true);
        Assert.Equal("feature/x", (await f.Service.LoadAsync(f.Root)).Branch);
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Only on feature");
        await f.Service.SwitchBranchAsync(f.Root, "main");
        var lost = await f.Service.GetUniqueCommitsAsync(f.Root, "feature/x");
        Assert.EndsWith("Only on feature", Assert.Single(lost));
        await f.Service.RenameBranchAsync(f.Root, "feature/x", "feature/y");
        await f.Service.DeleteBranchAsync(f.Root, "feature/y");
        Assert.DoesNotContain("feature/y", (await f.Service.LoadAsync(f.Root)).Branches);

        // A branch on the remote only: checked out as a tracking branch.
        await f.RunAsync("push", "-q", "origin", "main:remote-only");
        await f.RunAsync("fetch", "-q");
        var refs = (await f.Service.LoadAsync(f.Root)).Daily.Refs;
        Assert.Contains(refs, r => r.IsRemote && r.Name == "origin/remote-only");
        Assert.Contains(refs, r => r.IsTag && r.Name == "v1.0");
        Assert.Contains(refs, r => r.IsLocal && r.IsHead && r.Name == "main" && r.Upstream == "origin/main");
        Assert.DoesNotContain(refs, r => r.Name == "origin/HEAD");
        await f.Service.CheckoutTrackingAsync(f.Root, "origin/remote-only", "remote-only");
        var snapshot = await f.Service.LoadAsync(f.Root);
        Assert.Equal("remote-only", snapshot.Branch);
        Assert.Equal("origin/remote-only", snapshot.Daily.Refs.Single(r => r.IsLocal && r.Name == "remote-only").Upstream);
        await f.Service.SetUpstreamAsync(f.Root, "remote-only", null);
        Assert.Null((await f.Service.LoadAsync(f.Root)).Daily.Refs.Single(r => r.IsLocal && r.Name == "remote-only").Upstream);
        await f.Service.SetUpstreamAsync(f.Root, "remote-only", "origin/main");
        Assert.Equal("origin/main", (await f.Service.LoadAsync(f.Root)).Daily.Refs.Single(r => r.IsLocal && r.Name == "remote-only").Upstream);

        // Fetch and prune removes a remote branch deleted on the remote.
        await f.RunAsync("push", "-q", "origin", "--delete", "remote-only");
        await f.Service.FetchAsync(f.Root, prune: true);
        Assert.DoesNotContain((await f.Service.LoadAsync(f.Root)).Daily.Refs, r => r.Name == "origin/remote-only");
        await Assert.ThrowsAnyAsync<Exception>(() => f.Service.CreateBranchAsync(f.Root, "-bad", "main", false));
    }

    [Fact]
    public async Task CherryPickRevertResetAndImpact()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await f.RunAsync("switch", "-q", "-c", "side");
        await File.WriteAllTextAsync(f.File("side.txt"), "side\n");
        await f.RunAsync("add", "side.txt");
        await f.RunAsync("commit", "-q", "-m", "Side change");
        var side = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await f.RunAsync("switch", "-q", "main");
        await f.Service.CherryPickAsync(f.Root, side, false);
        Assert.Equal("side\n", await File.ReadAllTextAsync(f.File("side.txt")));
        var picked = (await f.RunAsync("rev-parse", "HEAD")).Trim();
        await f.Service.RevertAsync(f.Root, picked, false);
        Assert.False(File.Exists(f.File("side.txt")));
        Assert.StartsWith("Revert", (await f.RunAsync("log", "-1", "--format=%s")).Trim());

        var initial = (await f.RunAsync("rev-list", "--max-parents=0", "HEAD")).Trim();
        await File.WriteAllTextAsync(f.File("file.cs"), "dirty\n");
        var impact = await f.Service.GetResetImpactAsync(f.Root, initial);
        Assert.Equal(2, impact.Commits.Count);
        Assert.Equal(["file.cs"], impact.ChangedFiles);
        Assert.Null(impact.PushedTo);
        await f.Service.ResetAsync(f.Root, GitResetMode.Soft, picked);
        Assert.Equal(picked, (await f.RunAsync("rev-parse", "HEAD")).Trim());
        Assert.Contains((await f.Service.LoadAsync(f.Root)).Changes, c => c.Path == "side.txt" && c.IsStaged);
        await f.Service.ResetAsync(f.Root, GitResetMode.Mixed, picked);
        Assert.DoesNotContain((await f.Service.LoadAsync(f.Root)).Changes, c => c.IsStaged);
        await f.Service.ResetAsync(f.Root, GitResetMode.Hard, initial);
        Assert.Equal("original\n", await File.ReadAllTextAsync(f.File("file.cs")));
        Assert.Empty((await f.Service.LoadAsync(f.Root)).Changes);

        // Cherry-pick refuses with local changes to tracked files.
        await File.WriteAllTextAsync(f.File("file.cs"), "dirty\n");
        Assert.True(GitLocalChanges.Is(await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.CherryPickAsync(f.Root, side, false))));
    }

    [Fact]
    public async Task HistorySearchAndCompare()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        await File.WriteAllTextAsync(f.File("old name.txt"), "needle here\n" + string.Concat(Enumerable.Range(1, 20).Select(i => $"line {i}\n")));
        await f.RunAsync("add", "old name.txt");
        await f.RunAsync("commit", "-q", "-m", "Add the [special] file");
        await f.RunAsync("mv", "old name.txt", "new name.txt");
        await f.RunAsync("commit", "-q", "-m", "Rename it");
        await f.RunAsync("-c", "user.name=Other Person", "commit", "-q", "--allow-empty", "-m", "By someone else");

        Assert.Equal(["Add the [special] file"], (await f.Service.SearchHistoryAsync(f.Root, GitHistorySearchKind.Message, "[SPECIAL]", 200)).Select(c => c.Subject));
        Assert.Equal(["By someone else"], (await f.Service.SearchHistoryAsync(f.Root, GitHistorySearchKind.Author, "Other", 200)).Select(c => c.Subject));
        Assert.Equal(["Rename it", "Add the [special] file"], (await f.Service.SearchHistoryAsync(f.Root, GitHistorySearchKind.Path, "new name.txt", 200)).Select(c => c.Subject));
        Assert.Equal(["Add the [special] file"], (await f.Service.SearchHistoryAsync(f.Root, GitHistorySearchKind.Text, "needle", 200)).Select(c => c.Subject));

        // The first line came with the first of them; renaming the file changed no line.
        Assert.Equal(["Add the [special] file"], (await f.Service.SearchHistoryAsync(f.Root, GitHistorySearchKind.Lines, "new name.txt:1-2", 200)).Select(c => c.Subject));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.SearchHistoryAsync(f.Root, GitHistorySearchKind.Lines, "new name.txt", 200));

        await File.WriteAllTextAsync(f.File("new name.txt"), "needle changed\n" + string.Concat(Enumerable.Range(1, 20).Select(i => $"line {i}\n")));
        var (commit, files) = await f.Service.CompareWithWorkingTreeAsync(f.Root, "main~2", null);
        Assert.Equal((await f.RunAsync("rev-parse", "main~2")).Trim(), commit);
        var file = Assert.Single(files);
        Assert.Equal("new name.txt", file.Path);
        Assert.Equal("old name.txt", file.OriginalPath);
        var diff = await f.Service.GetWorkingCompareDiffAsync(f.Root, commit, "main~2", file);
        Assert.StartsWith("needle here\n", diff.Before);
        Assert.StartsWith("needle changed\n", diff.After);
        var (_, only) = await f.Service.CompareWithWorkingTreeAsync(f.Root, "main", "file.cs");
        Assert.Empty(only);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.CompareWithWorkingTreeAsync(f.Root, "no-such-ref", null));
    }

    [Fact]
    public async Task PullModesMergeAndRebaseAndRemembered()
    {
        using var f = await Fixture.CreateAsync();
        await f.InitialCommitAsync();
        var remote = await f.AddRemoteAsync();
        // Someone else pushes.
        var other = Path.Combine(f.Container, "other");
        await f.RunInAsync(f.Container, "clone", "-q", remote, other);
        await f.RunInAsync(other, "-c", "user.name=O", "-c", "user.email=o@example.invalid", "commit", "-q", "--allow-empty", "-m", "Theirs");
        await f.RunInAsync(other, "push", "-q");
        await f.RunAsync("commit", "-q", "--allow-empty", "-m", "Mine");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.PullAsync(f.Root, GitPullMode.FastForwardOnly));
        await f.Service.PullAsync(f.Root, GitPullMode.Rebase);
        Assert.Equal("Mine\nTheirs\nInitial commit", (await f.RunAsync("log", "--format=%s")).Trim());
        await f.RunInAsync(other, "-c", "user.name=O", "-c", "user.email=o@example.invalid", "commit", "-q", "--allow-empty", "-m", "Theirs 2");
        await f.RunInAsync(other, "pull", "-q", "--rebase");
        await f.RunInAsync(other, "push", "-q");
        await f.Service.PullAsync(f.Root, GitPullMode.Merge);
        Assert.Equal(2, (await f.RunAsync("log", "-1", "--format=%P")).Trim().Split(' ').Length);

        Assert.Equal(GitPullMode.FastForwardOnly, (await f.Service.LoadAsync(f.Root)).Daily.PullMode);
        await f.Service.SetPullModeAsync(f.Root, GitPullMode.Rebase);
        Assert.Equal(GitPullMode.Rebase, (await f.Service.LoadAsync(f.Root)).Daily.PullMode);
        await File.WriteAllTextAsync(f.File("file.cs"), "dirty\n");
        Assert.True(GitLocalChanges.Is(await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.PullAsync(f.Root, GitPullMode.Rebase))));
    }

    private sealed class Fixture : IDisposable
    {
        public string Container { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-ParityTests-" + Guid.NewGuid().ToString("N"));
        public string Root => Path.Combine(Container, "repository with spaces");
        public GitService Service { get; } = new();
        public string File(string name) => Path.GetFullPath(Path.Combine(Root, name));

        public static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            Directory.CreateDirectory(fixture.Root);
            await fixture.RunAsync("init", "-q", "--initial-branch=main");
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

        public async Task<string> AddRemoteAsync()
        {
            var remote = Path.Combine(Container, "remote.git");
            await RunInAsync(Container, "init", "-q", "--bare", "--initial-branch=main", remote);
            await RunAsync("remote", "add", "origin", remote);
            await RunAsync("push", "-q", "--set-upstream", "origin", "main");
            return remote;
        }

        public Task<string> RunAsync(params string[] arguments) => RunInAsync(Root, arguments);

        public async Task<string> RunInAsync(string directory, params string[] arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, await error);
            return await output;
        }

        public void Dispose()
        {
            if (!Directory.Exists(Container)) return;
            foreach (var file in Directory.EnumerateFiles(Container, "*", SearchOption.AllDirectories))
                System.IO.File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Container, recursive: true);
        }
    }
}
