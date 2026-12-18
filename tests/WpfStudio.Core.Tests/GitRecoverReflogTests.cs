using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

/// <summary>The reflog and stash parsers, the action words, the Undo plan and the path checks, without running Git.</summary>
public sealed class GitRecoverReflogTests
{
    private const string A = "1111111111111111111111111111111111111111", B = "2222222222222222222222222222222222222222", C = "3333333333333333333333333333333333333333", D = "4444444444444444444444444444444444444444";

    /// <summary>One record as <see cref="GitRecoverReflog.Format"/> writes it: NUL after every field, then the newline Git adds.</summary>
    private static string Record(params string[] fields) => string.Join('\0', fields) + "\0\n";

    [Fact]
    public void ParsesRecordsWhoseSubjectsHoldEveryOtherSeparator()
    {
        // The subjects carry \x01, ": ", "@{", braces, a tab and the text of a field separator.
        const string Odd = "fix: \u0001odd@{2} }\t%x00";
        var text = Record(B, "HEAD@{1797561500}", "commit (amend): " + Odd, "1797561400", Odd, A)
            + Record(A, "HEAD@{1797561450}", "reset: moving to HEAD~2", "1797561300", "First", "")
            + Record(C, "HEAD@{1797561000}", "merge topic: Merge made by the 'ort' strategy.", "1797561000", "Merge branch 'topic'", $"{A} {B}");
        var entries = GitRecoverReflog.Parse(text, "HEAD");

        Assert.Equal(3, entries.Count);
        Assert.Equal(["HEAD@{0}", "HEAD@{1}", "HEAD@{2}"], entries.Select(entry => entry.Selector));
        Assert.Equal([B, A, C], entries.Select(entry => entry.Id));
        Assert.Equal(Odd, entries[0].CommitSubject);
        Assert.Equal("commit (amend): " + Odd, entries[0].ReflogSubject);
        Assert.Equal(Odd, entries[0].Summary);
        Assert.Equal(GitRecoverAction.Amend, entries[0].Action);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797561500), entries[0].When);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797561400), entries[0].AuthorTime);
        Assert.Equal(1, entries[0].ParentCount);
        Assert.Equal(GitRecoverAction.Reset, entries[1].Action);
        Assert.Equal("moving to HEAD~2", entries[1].Summary);
        Assert.Equal(0, entries[1].ParentCount);
        Assert.Equal(2, entries[2].ParentCount);
        Assert.Equal("merge topic: Merge made by the 'ort' strategy.", entries[2].Summary);
    }

    [Fact]
    public void NamesSelectorsAfterTheBranchAndSkipsWhatIsNotACommit()
    {
        var text = Record(A, "main@{1797561000}", "commit: One", "1797561000", "One", "")
            + Record(new string('0', 40), "main@{1}", "branch: deleted", "0", "", "")
            + Record(B, "main@{not a time}", "commit: Two", "1797561100", "Two", A);
        var entries = GitRecoverReflog.Parse(text, "feature/x");
        Assert.Equal(["feature/x@{0}", "feature/x@{1}"], entries.Select(entry => entry.Selector));
        // A selector without a time falls back to the author time.
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797561100), entries[1].When);
        Assert.Empty(GitRecoverReflog.Parse("", "HEAD"));
        Assert.Empty(GitRecoverReflog.Parse("garbage\0with\0too few", "HEAD"));
    }

    [Theory]
    [InlineData("commit: Add the thing", GitRecoverAction.Commit, "commit")]
    [InlineData("commit (initial): First", GitRecoverAction.Commit, "commit")]
    [InlineData("commit (amend): Better title: with a colon", GitRecoverAction.Amend, "amend")]
    [InlineData("commit (merge): Merge branch 'x'", GitRecoverAction.Merge, "merge")]
    [InlineData("commit (cherry-pick): Picked", GitRecoverAction.CherryPick, "cherry-pick")]
    [InlineData("merge topic: Fast-forward", GitRecoverAction.Merge, "merge")]
    [InlineData("merge origin/main: Merge made by the 'ort' strategy.", GitRecoverAction.Merge, "merge")]
    [InlineData("checkout: moving from main to topic", GitRecoverAction.Checkout, "checkout")]
    [InlineData("reset: moving to HEAD~2", GitRecoverAction.Reset, "reset")]
    [InlineData("rebase (start): checkout main", GitRecoverAction.RebaseStart, "rebase start")]
    [InlineData("rebase -i (start): checkout HEAD~3", GitRecoverAction.RebaseStart, "rebase start")]
    [InlineData("rebase (pick): Topic 1", GitRecoverAction.Rebase, "rebase")]
    [InlineData("rebase (continue): Topic 2", GitRecoverAction.Rebase, "rebase")]
    [InlineData("rebase -i (squash): Squashed", GitRecoverAction.Rebase, "rebase")]
    [InlineData("rebase (finish): returning to refs/heads/topic", GitRecoverAction.RebaseFinish, "rebase done")]
    [InlineData("rebase -i (finish): returning to refs/heads/topic", GitRecoverAction.RebaseFinish, "rebase done")]
    [InlineData("rebase finished: returning to refs/heads/topic", GitRecoverAction.RebaseFinish, "rebase done")]
    [InlineData("pull --rebase origin main (start): checkout 1a2b3c4", GitRecoverAction.RebaseStart, "rebase start")]
    [InlineData("pull --rebase (finish): returning to refs/heads/main", GitRecoverAction.RebaseFinish, "rebase done")]
    [InlineData("pull: Fast-forward", GitRecoverAction.Pull, "pull")]
    [InlineData("pull origin main: Merge made by the 'ort' strategy.", GitRecoverAction.Pull, "pull")]
    [InlineData("initial pull", GitRecoverAction.Pull, "pull")]
    [InlineData("cherry-pick: Picked: again", GitRecoverAction.CherryPick, "cherry-pick")]
    [InlineData("revert: Revert \"Something\"", GitRecoverAction.Revert, "revert")]
    [InlineData("branch: Created from HEAD", GitRecoverAction.Branch, "branch")]
    [InlineData("Branch: renamed refs/heads/a to refs/heads/b", GitRecoverAction.Branch, "branch")]
    [InlineData("clone: from https://example.invalid/repo.git", GitRecoverAction.Clone, "clone")]
    [InlineData("am: Patch subject", GitRecoverAction.Other, "am")]
    [InlineData("update by hand", GitRecoverAction.Other, "update")]
    [InlineData("", GitRecoverAction.Other, "other")]
    public void ClassifiesWhatTheReflogSays(string subject, GitRecoverAction action, string badge)
    {
        Assert.Equal((action, badge), GitRecoverReflog.Classify(subject));
    }

    [Fact]
    public void KeepsOnlyCommitsShapedLikeAStashNewestFirst()
    {
        var text = Record(A, $"{B} {C}", "1797561000", "WIP on main: 1a2b3c4 Subject")
            + Record(B, $"{C} {D} {A}", "1797562000", "On feature/x: with untracked")
            + Record(C, D, "1797563000", "On main: one parent is a plain commit")
            + Record(D, $"{A} {B}", "1797564000", "Merge branch 'x'");
        var stashes = GitRecoverReflog.ParseStashes(text);
        Assert.Equal([B, A], stashes.Select(stash => stash.Id));
        Assert.Equal("feature/x", stashes[0].Branch);
        Assert.Equal("with untracked", stashes[0].Message);
        Assert.True(stashes[0].HasUntrackedFiles);
        Assert.Equal("Work in progress · 1a2b3c4 Subject", stashes[1].Message);
        Assert.False(stashes[1].HasUntrackedFiles);
    }

    [Fact]
    public void ReadsTheDanglingCommitsOfFsck()
    {
        var output = $"dangling blob {A}\ndangling commit {B}\r\nunreachable commit {C}\ndangling commit {B}\ndangling commit not-an-id\ndangling tree {D}\n";
        Assert.Equal([B], GitRecoverReflog.ParseDanglingCommits(output));
    }

    [Fact]
    public void RefusesABranchThatCouldBeAnOption()
    {
        Assert.Throws<ArgumentException>(() => GitRecoverReflog.Arguments("-x", 10));
        Assert.Throws<ArgumentException>(() => GitRecoverReflog.Arguments("a\nb", 10));
        Assert.Equal("refs/heads/feature/x", GitRecoverReflog.Arguments("feature/x", 10)[^2]);
        Assert.Equal("HEAD", GitRecoverReflog.Arguments(null, 10)[^2]);
    }

    [Fact]
    public void FindsFilesInTheWayOfIncomingPaths()
    {
        Assert.Equal(["a.txt", "dir", "file/inner.txt"], GitRecoverService.Obstructions(["a.txt", "dir/x.txt", "file"], ["a.txt", "b.txt", "dir", "file/inner.txt", "dirx/y"]));
        Assert.Empty(GitRecoverService.Obstructions([], ["a.txt"]));
        Assert.Empty(GitRecoverService.Obstructions(["a.txt"], []));
    }

    [Fact]
    public void ChecksABranchNameAsTyped()
    {
        string[] branches = ["trunk", "feature/x"];
        Assert.Equal("Enter a name for the branch.", GitRecoverService.QuickBranchProblem("  ", branches));
        Assert.Contains("already exists", GitRecoverService.QuickBranchProblem("trunk", branches));
        Assert.Contains("space", GitRecoverService.QuickBranchProblem("bad name", branches));
        Assert.Contains("two dots", GitRecoverService.QuickBranchProblem("a..b", branches));
        Assert.Contains("feature/x", GitRecoverService.QuickBranchProblem("feature", branches));
        Assert.Null(GitRecoverService.QuickBranchProblem("rescue/lost-work", branches));
    }

    private static GitRecoverEntry Entry(int index, string id, string subject, string name = "HEAD")
    {
        var (action, badge) = GitRecoverReflog.Classify(subject);
        return new(index, $"{name}@{{{index}}}", id, action, badge, subject, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "Subject of " + id[..1], 1);
    }

    [Fact]
    public void UndoUsesTheBranchsOwnPreviousPosition()
    {
        IReadOnlyList<GitRecoverEntry> head = [Entry(0, C, "rebase (finish): returning to refs/heads/topic"), Entry(1, C, "rebase (pick): Two"), Entry(2, B, "rebase (start): checkout trunk"), Entry(3, D, "checkout: moving from topic to trunk")];
        IReadOnlyList<GitRecoverEntry> branch = [Entry(0, C, "rebase (finish): refs/heads/topic onto " + D, "topic"), Entry(1, A, "commit: Two", "topic")];
        var undo = GitRecoverService.PlanUndo(head, branch, "topic", C, operationInProgress: false);
        Assert.NotNull(undo);
        Assert.Equal((C, A, "topic", "rebase"), (undo.From, undo.To, undo.Branch, undo.ActionText));
        Assert.Equal("Undo rebase", undo.Label);
        Assert.Contains("from 3333333 “Subject of 3” back to 1111111 “Subject of 1”", undo.ConfirmText);
        Assert.Contains("move topic back to 1111111", undo.BarText);
    }

    [Fact]
    public void WithoutABranchReflogUndoFallsBackToHeadsEntries()
    {
        IReadOnlyList<GitRecoverEntry> rebase = [Entry(0, C, "rebase (finish): returning to refs/heads/topic"), Entry(1, C, "rebase (pick): Two"), Entry(2, B, "rebase (pick): One"), Entry(3, D, "rebase (start): checkout trunk"), Entry(4, A, "commit: Two")];
        Assert.Equal(A, GitRecoverService.PlanUndo(rebase, [], "topic", C, false)!.To);
        IReadOnlyList<GitRecoverEntry> amend = [Entry(0, B, "commit (amend): Better"), Entry(1, A, "commit: Good")];
        var undo = GitRecoverService.PlanUndo(amend, [], "trunk", B, false)!;
        Assert.Equal((B, A), (undo.From, undo.To));
        Assert.Equal("The last Git action was an amend on trunk. Undo it to move trunk back to 1111111 “Subject of 1”, where it was before.", undo.BarText);
        Assert.Contains("stay staged", undo.ConfirmText);
    }

    [Fact]
    public void UndoIsNotOfferedWhenThereIsNothingToUndo()
    {
        IReadOnlyList<GitRecoverEntry> reset = [Entry(0, B, "reset: moving to HEAD~1"), Entry(1, A, "commit: Two")];
        IReadOnlyList<GitRecoverEntry> noOp = [Entry(0, A, "reset: moving to HEAD"), Entry(1, A, "commit: Two")];
        IReadOnlyList<GitRecoverEntry> commit = [Entry(0, B, "commit: Three"), Entry(1, A, "commit: Two")];
        IReadOnlyList<GitRecoverEntry> branchElsewhere = [Entry(0, D, "commit: Other", "trunk"), Entry(1, A, "commit: Two", "trunk")];
        Assert.NotNull(GitRecoverService.PlanUndo(reset, [], "trunk", B, false));
        Assert.Null(GitRecoverService.PlanUndo(reset, [], null, B, false));
        Assert.Null(GitRecoverService.PlanUndo(reset, [], "trunk", B, operationInProgress: true));
        Assert.Null(GitRecoverService.PlanUndo(reset, [], "trunk", C, false));
        Assert.Null(GitRecoverService.PlanUndo(noOp, [], "trunk", A, false));
        Assert.Null(GitRecoverService.PlanUndo(commit, [], "trunk", B, false));
        // A branch reflog that does not end with this action says nothing about where the branch was before it.
        Assert.Null(GitRecoverService.PlanUndo(reset, branchElsewhere, "trunk", B, false));
        Assert.Null(GitRecoverService.PlanUndo([], [], "trunk", B, false));
    }
}
