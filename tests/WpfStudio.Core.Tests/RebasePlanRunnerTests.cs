using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Git.RebasePlan;
using A = WpfStudio.Core.Git.RebasePlan.RebasePlanAction;

namespace WpfStudio.Core.Tests;

/// <summary>
/// The rebase runner against real temporary repositories, in a folder whose name has spaces and a non-ASCII letter. Each repository
/// has a local identity, no signing and no line-ending conversion; nothing global is changed and no shell is used by the tests.
/// </summary>
public sealed class RebasePlanRunnerTests
{
    private readonly RebasePlanRunner _runner = new();

    private static RebasePlanStep[] Steps(RebasePlanRange range, params A[] actions) =>
        [.. range.Commits.Select((commit, index) => new RebasePlanStep(commit, index < actions.Length ? actions[index] : A.Pick))];

    private static RebasePlanStep[] Order(RebasePlanRange range, params int[] order) => [.. order.Select(index => new RebasePlanStep(range.Commits[index]))];

    private Task<RebasePlanRange> LastAsync(Repo repo, int count) => _runner.ReadRangeAsync(repo.Root, RebasePlanOnto.LastCommits, count);

    private Task<RebasePlanRunResult> StartAsync(Repo repo, RebasePlanRange range, IReadOnlyList<RebasePlanStep> steps, bool autostash = false, CancellationToken cancellationToken = default) =>
        _runner.StartAsync(new(repo.Root, repo.Branch, range, steps, autostash), cancellationToken);

    /// <summary>A base commit and four commits that each add their own file, so any order applies cleanly.</summary>
    private static Repo FourFiles()
    {
        var repo = Repo.Create();
        repo.Commit("base.txt", "base", "Base");
        for (var i = 1; i <= 4; i++) repo.Commit($"f{i}.txt", $"{i}\n", $"Commit {i}");
        return repo;
    }

    // ------------------------------------------------------------------ Reading

    [Fact]
    public async Task TheRangeListsTheLastCommitsOldestFirstWithTheirMessages()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 3);
        Assert.Equal(["Commit 2", "Commit 3", "Commit 4"], range.Commits.Select(commit => commit.Subject));
        Assert.Equal(repo.Rev("HEAD~3"), range.UpstreamId);
        Assert.Equal(repo.Rev("HEAD"), range.HeadId);
        Assert.True(range.BaseUnchanged);
        Assert.All(range.Commits, commit => Assert.Equal("Rebase tester", commit.Author));
        Assert.All(range.Commits, commit => Assert.False(commit.IsPushed));
    }

    [Fact]
    public async Task EveryCommitOfTheBranchMeansARootRebase()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 99);
        Assert.Null(range.UpstreamId);
        Assert.Equal(5, range.Commits.Count);
        Assert.Equal(0, range.Commits[0].ParentCount);
    }

    [Fact]
    public async Task TheRepositoryKnowsItsBranchesUpstreamAndDefault()
    {
        using var remote = Repo.CreateBare();
        using var repo = FourFiles();
        repo.Git("remote", "add", "origin", remote.Root);
        repo.Git("push", "--quiet", "-u", "origin", "main");
        repo.Git("switch", "--quiet", "-c", "topic");
        repo.Commit("t.txt", "t", "Topic work");
        repo.Git("push", "--quiet", "-u", "origin", "topic");
        repo.Git("remote", "set-head", "origin", "main");
        var repository = await _runner.ReadRepositoryAsync(Path.Combine(repo.Root, "base.txt"));
        // Compared by name: Windows may give the temp folder as a short 8.3 path where Git gives the long one.
        Assert.Equal("repo with spaces é", Path.GetFileName(repository.Root));
        Assert.Equal(("topic", "origin/topic", "origin/main"), (repository.Branch, repository.Upstream, repository.DefaultBranch));
        Assert.Equal(["origin/topic (upstream)", "origin/main (default branch)", "main", "The last N commits"], repository.OntoChoices.Select(choice => choice.Label));
        Assert.Equal(6, repository.CommitCount);
        Assert.False(repository.IsDirty);
        Assert.Null(repository.InProgress);
    }

    [Fact]
    public async Task CommitsOnARemoteBranchAreMarkedPushed()
    {
        using var remote = Repo.CreateBare();
        using var repo = FourFiles();
        repo.Git("remote", "add", "origin", remote.Root);
        repo.Git("push", "--quiet", "origin", "HEAD~2:refs/heads/main");
        repo.Git("fetch", "--quiet", "origin");
        var range = await LastAsync(repo, 4);
        Assert.Equal([true, true, false, false], range.Commits.Select(commit => commit.IsPushed));
        var preview = RebasePlanRules.Preview(Order(range, 1, 0, 2, 3), new(range.Commits));
        Assert.True(preview.NeedsForcePush);
    }

    [Fact]
    public async Task OntoAnotherBranchMarksChangesItAlreadyHas()
    {
        using var repo = FourFiles();
        repo.Git("switch", "--quiet", "-c", "topic", "HEAD~2");
        repo.Commit("t1.txt", "t1", "Topic one");
        repo.Git("cherry-pick", "main");
        repo.Commit("t2.txt", "t2", "Topic two");
        var range = await _runner.ReadRangeAsync(repo.Root, new("main", "main"), 0);
        Assert.False(range.BaseUnchanged);
        Assert.Equal(repo.Rev("main"), range.UpstreamId);
        Assert.Equal(["Topic one", "Commit 4", "Topic two"], range.Commits.Select(commit => commit.Subject));
        Assert.Equal([false, true, false], range.Commits.Select(commit => commit.IsOnTarget));

        var result = await StartAsync(repo, range, Steps(range, A.Pick, A.Drop, A.Pick));
        Assert.True(result.Completed);
        Assert.Equal(["Base", "Commit 1", "Commit 2", "Commit 3", "Commit 4", "Topic one", "Topic two"], repo.Subjects());
    }

    // ------------------------------------------------------------------ Running plans

    [Fact]
    public async Task ReorderingCommitsRewritesTheBranch()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 4);
        var result = await StartAsync(repo, range, Order(range, 3, 0, 2, 1));
        Assert.True(result.Completed);
        Assert.Equal(["Base", "Commit 4", "Commit 1", "Commit 3", "Commit 2"], repo.Subjects());
        Assert.Equal("4\n", repo.Read("f4.txt"));
        Assert.Null(await _runner.ReadStopAsync(repo.Root));
    }

    [Fact]
    public async Task RewordingKeepsQuotesSeveralLinesHashLinesAndNonAsciiExactly()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 2);
        const string message = "Fix \"quoted\" and 'single' — café ✓\n\n# This line starts with a hash\n#also this one\n\nLast line with $HOME and `ticks`\n";
        var result = await StartAsync(repo, range, [new(range.Commits[0], A.Reword, message.Replace("\n", "\r\n", StringComparison.Ordinal)), new(range.Commits[1])]);
        Assert.True(result.Completed);
        Assert.Equal(message, repo.Message("HEAD~1"));
        Assert.Equal("Commit 4\n", repo.Message("HEAD"));
    }

    [Fact]
    public async Task RewordingKeepsTheAuthorAndTheAuthorDate()
    {
        using var repo = FourFiles();
        var before = repo.Git("show", "-s", "--format=%an|%ae|%ad", "--date=raw", "HEAD");
        var range = await LastAsync(repo, 1);
        await StartAsync(repo, range, [new(range.Commits[0], A.Reword, "Renamed")]);
        Assert.Equal(before, repo.Git("show", "-s", "--format=%an|%ae|%ad", "--date=raw", "HEAD"));
        Assert.Equal("Renamed\n", repo.Message("HEAD"));
    }

    [Fact]
    public async Task SquashingWithTheJoinedMessageKeepsBothMessages()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 3);
        var steps = Steps(range, A.Pick, A.Squash, A.Pick);
        var preview = RebasePlanRules.Preview(steps, new(range.Commits));
        var result = await StartAsync(repo, range, steps);
        Assert.True(result.Completed);
        Assert.Equal(["Base", "Commit 1", "Commit 2", "Commit 4"], repo.Subjects());
        Assert.Equal("Commit 2\n\nCommit 3\n", repo.Message("HEAD~1"));
        Assert.Equal(["f2.txt", "f3.txt"], repo.FilesIn("HEAD~1"));
        Assert.Equal(["Commit 2", "Commit 4"], preview.Commits.Select(commit => commit.Subject));
    }

    [Fact]
    public async Task SquashingWithAnEditedMessageUsesIt()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 3);
        var result = await StartAsync(repo, range, [new(range.Commits[0], A.Pick, "Both at once\n\n# with a hash line"), new(range.Commits[1], A.Squash), new(range.Commits[2], A.Squash)]);
        Assert.True(result.Completed);
        Assert.Equal(["Base", "Commit 1", "Both at once"], repo.Subjects());
        Assert.Equal("Both at once\n\n# with a hash line\n", repo.Message("HEAD"));
        Assert.Equal(["f2.txt", "f3.txt", "f4.txt"], repo.FilesIn("HEAD"));
    }

    [Fact]
    public async Task FixupKeepsTheFirstMessageAndBothChanges()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 2);
        await StartAsync(repo, range, Steps(range, A.Pick, A.Fixup));
        Assert.Equal(["Base", "Commit 1", "Commit 2", "Commit 3"], repo.Subjects());
        Assert.Equal("Commit 3\n", repo.Message("HEAD"));
        Assert.Equal(["f3.txt", "f4.txt"], repo.FilesIn("HEAD"));
    }

    [Fact]
    public async Task DroppingACommitRemovesItsChange()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 4);
        await StartAsync(repo, range, Steps(range, A.Pick, A.Drop, A.Pick, A.Pick));
        Assert.Equal(["Base", "Commit 1", "Commit 3", "Commit 4"], repo.Subjects());
        Assert.False(File.Exists(repo.PathOf("f2.txt")));
    }

    [Fact]
    public async Task AMixOfActionsRunsInOnePass()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 4);
        RebasePlanStep[] steps =
        [
            new(range.Commits[3], A.Reword, "Fourth, now first\n\n# moved, so Git copies this message"),
            new(range.Commits[0], A.Pick),
            new(range.Commits[2], A.Fixup),
            new(range.Commits[1], A.Drop)
        ];
        var result = await StartAsync(repo, range, steps);
        Assert.True(result.Completed);
        Assert.Equal(["Base", "Fourth, now first", "Commit 1"], repo.Subjects());
        Assert.Equal(["f1.txt", "f3.txt"], repo.FilesIn("HEAD"));
        Assert.False(File.Exists(repo.PathOf("f2.txt")));
        Assert.Equal("Fourth, now first\n\n# moved, so Git copies this message\n", repo.Message("HEAD~1"));
    }

    [Fact]
    public async Task TheFirstCommitOfTheBranchCanBeReworded()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 5);
        Assert.Null(range.UpstreamId);
        await StartAsync(repo, range, [new(range.Commits[0], A.Reword, "Initial commit"), .. range.Commits.Skip(1).Select(commit => new RebasePlanStep(commit))]);
        Assert.Equal(["Initial commit", "Commit 1", "Commit 2", "Commit 3", "Commit 4"], repo.Subjects());
    }

    [Fact]
    public async Task UserEditorsAutosquashAndMissingCommitChecksDoNotGetInTheWay()
    {
        using var repo = FourFiles();
        repo.Git("config", "core.editor", "wpfstudio-no-such-editor");
        repo.Git("config", "sequence.editor", "wpfstudio-no-such-sequence-editor");
        repo.Git("config", "rebase.autoSquash", "true");
        repo.Git("config", "rebase.missingCommitsCheck", "error");
        repo.Git("config", "commit.cleanup", "strip");
        repo.Write("f5.txt", "5");
        repo.Git("add", "f5.txt");
        repo.Git("commit", "--quiet", "--cleanup=verbatim", "-m", "fixup! Commit 1\n\n# a hash line in a commit Git picks again");
        var range = await LastAsync(repo, 5);
        // Leave the fix-up where it is: the plan, not rebase.autoSquash, decides the order.
        var result = await StartAsync(repo, range, [new(range.Commits[0], A.Reword, "One\n\n# hash kept"), .. range.Commits.Skip(1).Select(commit => new RebasePlanStep(commit))]);
        Assert.True(result.Completed);
        Assert.Equal(["Base", "One", "Commit 2", "Commit 3", "Commit 4", "fixup! Commit 1"], repo.Subjects());
        Assert.Equal("One\n\n# hash kept\n", repo.Message("HEAD~4"));
        Assert.Equal("fixup! Commit 1\n\n# a hash line in a commit Git picks again\n", repo.Message("HEAD"));
    }

    [Fact]
    public async Task AutosquashOrderingRunsAsPlanned()
    {
        using var repo = FourFiles();
        repo.Commit("f1.txt", "1 fixed\n", "fixup! Commit 1");
        var range = await LastAsync(repo, 5);
        var steps = RebasePlanRules.AutoSquash([.. range.Commits.Select(commit => new RebasePlanStep(commit))]);
        await StartAsync(repo, range, steps);
        Assert.Equal(["Base", "Commit 1", "Commit 2", "Commit 3", "Commit 4"], repo.Subjects());
        Assert.Equal("1 fixed\n", repo.Read("f1.txt"));
        Assert.Equal("1 fixed\n", repo.Git("show", "HEAD~3:f1.txt"));
    }

    [Fact]
    public async Task APlanForAnOldHeadIsRefused()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 2);
        repo.Commit("late.txt", "late", "Late commit");
        var head = repo.Rev("HEAD");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(repo, range, Order(range, 1, 0)));
        Assert.Contains("changed since the plan", error.Message, StringComparison.Ordinal);
        Assert.Equal(head, repo.Rev("HEAD"));
    }

    [Fact]
    public async Task AnInvalidPlanIsRefusedBeforeAnythingChanges()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(repo, range, Steps(range, A.Squash, A.Pick)));
        Assert.False(repo.HasRef(RebasePlanRunner.BackupRef("main")));
    }

    // ------------------------------------------------------------------ Backup and undo

    [Fact]
    public async Task StartRecordsABackupThatUndoRestores()
    {
        using var repo = FourFiles();
        var original = repo.Rev("HEAD");
        var range = await LastAsync(repo, 3);
        await StartAsync(repo, range, Order(range, 2, 1, 0));
        Assert.NotEqual(original, repo.Rev("HEAD"));
        Assert.Equal(original, repo.Rev(RebasePlanRunner.BackupRef("main")));
        var repository = await _runner.ReadRepositoryAsync(repo.Root);
        Assert.Equal(original, repository.BackupId);

        Assert.Equal(original, await _runner.UndoAsync(repo.Root, "main"));
        Assert.Equal(original, repo.Rev("HEAD"));
        Assert.Equal("", repo.Git("status", "--porcelain"));
    }

    [Fact]
    public async Task UndoRefusesOnAnotherBranch()
    {
        using var repo = FourFiles();
        var range = await LastAsync(repo, 2);
        await StartAsync(repo, range, Order(range, 1, 0));
        repo.Git("switch", "--quiet", "-c", "other");
        var head = repo.Rev("HEAD");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _runner.UndoAsync(repo.Root, "main"));
        Assert.Equal(head, repo.Rev("HEAD"));
    }

    [Fact]
    public async Task UndoWithoutABackupIsRefused()
    {
        using var repo = FourFiles();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _runner.UndoAsync(repo.Root, "main"));
        Assert.Contains("no backup", error.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ Stops

    /// <summary>Commit 1 and 2 both change c.txt, so picking 2 without 1 conflicts.</summary>
    private static Repo Conflicting()
    {
        var repo = Repo.Create();
        repo.Commit("c.txt", "a\n", "Base");
        repo.Commit("c.txt", "b\n", "Commit 1");
        repo.Commit("c.txt", "c\n", "Commit 2");
        repo.Commit("other.txt", "o\n", "Commit 3");
        return repo;
    }

    [Fact]
    public async Task AConflictStopsAndContinueFinishesAfterItIsResolved()
    {
        using var repo = Conflicting();
        var range = await LastAsync(repo, 3);
        var result = await StartAsync(repo, range, Steps(range, A.Drop, A.Pick, A.Pick));
        var stop = Assert.IsType<RebasePlanStop>(result.Stop);
        Assert.Equal(RebasePlanStopKind.Conflict, stop.Kind);
        Assert.Equal(["c.txt"], stop.ConflictedFiles);
        Assert.Equal("Commit 2", stop.Subject);
        Assert.Equal(range.Commits[1].Id, stop.Progress.StoppedId);
        Assert.Equal("main", stop.Progress.Branch);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _runner.ContinueAsync(repo.Root));
        repo.Write("c.txt", "c\n");
        repo.Git("add", "c.txt");
        var continued = await _runner.ContinueAsync(repo.Root);
        Assert.True(continued.Completed);
        Assert.Equal(["Base", "Commit 2", "Commit 3"], repo.Subjects());
        Assert.Equal("c\n", repo.Read("c.txt"));
    }

    [Fact]
    public async Task ContinueKeepsTheHashLinesOfTheStoppedCommit()
    {
        using var repo = Repo.Create();
        repo.Commit("c.txt", "a\n", "Base");
        repo.Commit("c.txt", "b\n", "Commit 1");
        repo.Write("c.txt", "c\n");
        repo.Git("add", "c.txt");
        repo.Git("commit", "--quiet", "--cleanup=verbatim", "-m", "Commit 2\n\n# kept hash line");
        repo.Git("config", "commit.cleanup", "strip");
        var range = await LastAsync(repo, 2);
        Assert.Equal(RebasePlanStopKind.Conflict, (await StartAsync(repo, range, Steps(range, A.Drop, A.Pick))).Stop!.Kind);
        repo.Write("c.txt", "c\n");
        repo.Git("add", "c.txt");
        Assert.True((await _runner.ContinueAsync(repo.Root)).Completed);
        Assert.Equal("Commit 2\n\n# kept hash line\n", repo.Message("HEAD"));
    }

    [Fact]
    public async Task AConflictInASquashContinuesWithTheWrittenMessage()
    {
        using var repo = Conflicting();
        repo.Commit("c.txt", "d\n", "Commit 4");
        var range = await LastAsync(repo, 4);
        // Commit 2 squashed into Commit 3 (moved first) conflicts: c.txt is still "a" there.
        RebasePlanStep[] steps = [new(range.Commits[0], A.Drop), new(range.Commits[2], A.Pick, "Combined\n\n# hash"), new(range.Commits[1], A.Squash), new(range.Commits[3], A.Drop)];
        var result = await StartAsync(repo, range, steps);
        Assert.Equal(RebasePlanStopKind.Conflict, result.Stop!.Kind);
        repo.Write("c.txt", "c\n");
        repo.Git("add", "c.txt");
        Assert.True((await _runner.ContinueAsync(repo.Root)).Completed);
        Assert.Equal(["Base", "Combined"], repo.Subjects());
        Assert.Equal("Combined\n\n# hash\n", repo.Message("HEAD"));
    }

    [Fact]
    public async Task SkipLeavesTheStoppedCommitOut()
    {
        using var repo = Conflicting();
        var range = await LastAsync(repo, 3);
        await StartAsync(repo, range, Steps(range, A.Drop, A.Pick, A.Pick));
        var result = await _runner.SkipAsync(repo.Root);
        Assert.True(result.Completed);
        Assert.Equal(["Base", "Commit 3"], repo.Subjects());
        Assert.Equal("a\n", repo.Read("c.txt"));
    }

    [Fact]
    public async Task AbortRestoresTheExactCommit()
    {
        using var repo = Conflicting();
        var original = repo.Rev("HEAD");
        var range = await LastAsync(repo, 3);
        await StartAsync(repo, range, Steps(range, A.Drop, A.Pick, A.Pick));
        await _runner.AbortAsync(repo.Root);
        Assert.Equal(original, repo.Rev("HEAD"));
        Assert.Equal("main", repo.Git("symbolic-ref", "--short", "HEAD").Trim());
        Assert.Equal("", repo.Git("status", "--porcelain"));
        Assert.Null(await _runner.ReadStopAsync(repo.Root));
    }

    [Fact]
    public async Task ARebaseInProgressIsReportedAndBlocksANewOne()
    {
        using var repo = Conflicting();
        var range = await LastAsync(repo, 3);
        await StartAsync(repo, range, Steps(range, A.Drop, A.Pick, A.Pick));
        var repository = await _runner.ReadRepositoryAsync(repo.Root);
        Assert.NotNull(repository.InProgress);
        Assert.Equal(RebasePlanStopKind.Conflict, repository.InProgress!.Kind);
        // HEAD is detached while Git rebases, so the branch is named here rather than read.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _runner.StartAsync(new(repo.Root, "main", range, Steps(range, A.Drop), false)));
        Assert.Contains("already in progress", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARebaseStartedOutsideIsReported()
    {
        using var repo = Conflicting();
        repo.Git("switch", "--quiet", "-c", "topic", "HEAD~2");
        repo.Commit("c.txt", "x\n", "Topic change");
        var run = repo.TryGit("rebase", "main");
        Assert.NotEqual(0, run);
        var stop = await _runner.ReadStopAsync(repo.Root);
        Assert.NotNull(stop);
        Assert.Equal(RebasePlanStopKind.Conflict, stop!.Kind);
        Assert.Equal("topic", stop.Progress.Branch);
        Assert.Equal("Topic change", stop.Subject);
        await _runner.AbortAsync(repo.Root);
        Assert.Equal(["Base", "Commit 1", "Topic change"], repo.Subjects());
    }

    [Fact]
    public async Task ASigningFailureStopsLikeAConflictAndAbortRestores()
    {
        using var repo = FourFiles();
        var original = repo.Rev("HEAD");
        repo.Git("config", "commit.gpgsign", "true");
        repo.Git("config", "gpg.format", "openpgp");
        repo.Git("config", "gpg.program", "wpfstudio-no-such-gpg-program");
        var range = await LastAsync(repo, 2);
        var result = await StartAsync(repo, range, Order(range, 1, 0));
        var stop = Assert.IsType<RebasePlanStop>(result.Stop);
        Assert.Equal(RebasePlanStopKind.CommitFailed, stop.Kind);
        Assert.Empty(stop.ConflictedFiles);
        Assert.NotEmpty(stop.Output);
        await _runner.AbortAsync(repo.Root);
        Assert.Equal(original, repo.Rev("HEAD"));
    }

    // ------------------------------------------------------------------ Uncommitted changes

    [Fact]
    public async Task UncommittedChangesAreRefusedWithoutTheStashChoice()
    {
        using var repo = FourFiles();
        repo.Write("base.txt", "edited");
        var head = repo.Rev("HEAD");
        var range = await LastAsync(repo, 2);
        Assert.True((await _runner.ReadRepositoryAsync(repo.Root)).IsDirty);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(repo, range, Order(range, 1, 0)));
        Assert.Contains("uncommitted changes", error.Message, StringComparison.Ordinal);
        Assert.Equal(head, repo.Rev("HEAD"));
        Assert.Equal("edited", repo.Read("base.txt"));
    }

    [Fact]
    public async Task TheStashChoiceRestoresUncommittedChangesAfter()
    {
        using var repo = FourFiles();
        repo.Write("base.txt", "edited");
        var range = await LastAsync(repo, 2);
        var result = await StartAsync(repo, range, Order(range, 1, 0), autostash: true);
        Assert.True(result.Completed);
        Assert.False(result.AutostashConflicted);
        Assert.Equal(["Base", "Commit 1", "Commit 2", "Commit 4", "Commit 3"], repo.Subjects());
        Assert.Equal("edited", repo.Read("base.txt"));
        Assert.Equal("", repo.Git("stash", "list"));
    }

    [Fact]
    public async Task StashedChangesThatConflictStayInTheStashAndAreReported()
    {
        using var repo = FourFiles();
        repo.Write("f4.txt", "edited 4\n");
        var range = await LastAsync(repo, 2);
        var result = await StartAsync(repo, range, Steps(range, A.Pick, A.Drop), autostash: true);
        Assert.True(result.Completed);
        Assert.True(result.AutostashConflicted);
        Assert.NotEqual("", repo.Git("stash", "list"));
    }

    // ------------------------------------------------------------------ Merges and cancellation

    [Fact]
    public async Task AMergeCommitInTheRangeIsRefused()
    {
        using var repo = FourFiles();
        repo.Git("switch", "--quiet", "-c", "side", "HEAD~1");
        repo.Commit("side.txt", "s", "Side");
        repo.Git("switch", "--quiet", "main");
        repo.Git("merge", "--quiet", "--no-ff", "--no-edit", "side");
        var range = await LastAsync(repo, 2);
        Assert.Contains(range.Commits, commit => commit.IsMerge);
        var steps = range.Commits.Select(commit => new RebasePlanStep(commit, commit.IsMerge ? A.Pick : A.Drop)).ToArray();
        Assert.Contains("--rebase-merges", RebasePlanRules.Preview(steps, new(range.Commits)).Problem, StringComparison.Ordinal);
        var head = repo.Rev("HEAD");
        await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(repo, range, steps));
        Assert.Equal(head, repo.Rev("HEAD"));
    }

    [Fact]
    public async Task ACancelledStartChangesNothing()
    {
        using var repo = FourFiles();
        var head = repo.Rev("HEAD");
        var range = await LastAsync(repo, 2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StartAsync(repo, range, Order(range, 1, 0), cancellationToken: new CancellationToken(true)));
        Assert.Equal(head, repo.Rev("HEAD"));
        Assert.False(repo.HasRef(RebasePlanRunner.BackupRef("main")));
        Assert.Null(await _runner.ReadStopAsync(repo.Root));
    }

    [Fact]
    public async Task CancellingWhileGitRunsLeavesTheBranchUntouchedFinishedOrReported()
    {
        using var repo = Repo.Create();
        repo.Commit("base.txt", "base", "Base");
        for (var i = 0; i < 40; i++) repo.Commit($"n{i}.txt", $"{i}\n", $"Commit {i}");
        var head = repo.Rev("HEAD");
        var range = await LastAsync(repo, 40);
        using var cancel = new CancellationTokenSource();
        var run = StartAsync(repo, range, [.. range.Commits.Reverse().Select(commit => new RebasePlanStep(commit))], cancellationToken: cancel.Token);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(150));
        try
        {
            await run;
        }
        catch (OperationCanceledException) { /* The point of the test: what is left behind. */ }
        var stop = await _runner.ReadStopAsync(repo.Root);
        var finished = repo.Subjects() is var subjects && subjects.Count == 41 && subjects[1] == "Commit 39";
        Assert.True(stop is not null || repo.Rev("HEAD") == head || finished, "The repository must be untouched, rebased, or stopped in a state the form reports.");
    }

    // ------------------------------------------------------------------ Test repository

    private sealed class Repo : IDisposable
    {
        private readonly string _folder;

        private Repo(string folder, string root)
        {
            _folder = folder;
            Root = root;
        }

        public string Root { get; }
        public string Branch => Git("symbolic-ref", "--short", "HEAD").Trim();
        public string PathOf(string name) => System.IO.Path.Combine(Root, name);

        public static Repo Create()
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WpfStudio-RebasePlan-" + Guid.NewGuid().ToString("N"));
            var repo = new Repo(folder, System.IO.Path.Combine(folder, "repo with spaces é"));
            Directory.CreateDirectory(repo.Root);
            repo.Git("init", "--quiet", "--initial-branch=main");
            repo.Git("config", "user.name", "Rebase tester");
            repo.Git("config", "user.email", "rebase@example.invalid");
            repo.Git("config", "commit.gpgsign", "false");
            repo.Git("config", "core.autocrlf", "false");
            return repo;
        }

        public static Repo CreateBare()
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WpfStudio-RebasePlan-" + Guid.NewGuid().ToString("N"));
            var repo = new Repo(folder, System.IO.Path.Combine(folder, "remote é.git"));
            Directory.CreateDirectory(repo.Root);
            repo.Git("init", "--quiet", "--bare", "--initial-branch=main");
            return repo;
        }

        public void Write(string name, string text) => File.WriteAllText(PathOf(name), text);
        public string Read(string name) => File.ReadAllText(PathOf(name));

        public void Commit(string file, string text, string message)
        {
            Write(file, text);
            Git("add", "--", file);
            Git("commit", "--quiet", "-m", message);
        }

        public string Rev(string spec) => Git("rev-parse", "--verify", spec).Trim();
        public bool HasRef(string name) => TryGit("rev-parse", "--verify", "--quiet", name) == 0;
        public string Message(string spec) => Git("log", "-1", "--format=%B", spec).TrimEnd('\n') + "\n";
        public IReadOnlyList<string> Subjects() => Git("log", "--reverse", "--format=%s").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        public IReadOnlyList<string> FilesIn(string spec) => Git("diff-tree", "--no-commit-id", "--name-only", "-r", spec).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();

        public string Git(params string[] arguments)
        {
            var (code, output, error) = Run(arguments);
            Assert.True(code == 0, $"git {string.Join(' ', arguments)} failed: {error}");
            return output;
        }

        public int TryGit(params string[] arguments) => Run(arguments).ExitCode;

        private (int ExitCode, string Output, string Error) Run(string[] arguments)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var argument in new[] { "-c", "core.quotepath=false" }.Concat(arguments)) start.ArgumentList.Add(argument);
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GIT_EDITOR"] = ":";
            start.Environment["GIT_SEQUENCE_EDITOR"] = ":";
            foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE" }) start.Environment.Remove(name);
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output.GetAwaiter().GetResult(), error);
        }

        public void Dispose()
        {
            try
            {
                ClearReadOnly(_folder);
                Directory.Delete(_folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Left in the temp folder. */ }
        }

        private static void ClearReadOnly(string folder)
        {
            if (!Directory.Exists(folder)) return;
            // Git marks its object files read-only, which Directory.Delete refuses on Windows.
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        }
    }
}
