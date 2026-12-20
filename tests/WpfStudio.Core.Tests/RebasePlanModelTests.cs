using WpfStudio.Core.Git.RebasePlan;
using A = WpfStudio.Core.Git.RebasePlan.RebasePlanAction;

namespace WpfStudio.Core.Tests;

/// <summary>The rebase plan's pure rules: grouping, checks, preview, the todo, autosquash ordering, message text and Git's state files.</summary>
public sealed class RebasePlanModelTests
{
    private static RebasePlanCommit C(string id, string message, bool pushed = false, int parents = 1, bool onTarget = false) =>
        new(id.PadRight(40, '0'), id, "Ada", "2026-01-01T10:00:00+00:00", RebasePlanText.Normalize(message), parents, pushed, onTarget);

    private static readonly RebasePlanCommit One = C("aaaaaaa", "First"), Two = C("bbbbbbb", "Second"), Three = C("ccccccc", "Third"), Four = C("ddddddd", "Fourth");
    private static readonly RebasePlanCommit[] Original = [One, Two, Three, Four];

    private static RebasePlanStep[] Plan(params (RebasePlanCommit Commit, A Action)[] rows) => [.. rows.Select(row => new RebasePlanStep(row.Commit, row.Action))];
    private static RebasePlanStep[] AllPick() => Plan((One, A.Pick), (Two, A.Pick), (Three, A.Pick), (Four, A.Pick));

    private static RebasePlanPreview Preview(IReadOnlyList<RebasePlanStep> steps, bool baseUnchanged = true, bool dirty = false, bool autostash = false, IReadOnlyList<RebasePlanCommit>? original = null) =>
        RebasePlanRules.Preview(steps, new(original ?? Original, baseUnchanged, dirty, autostash));

    // ------------------------------------------------------------------ Groups

    [Fact]
    public void EveryPickStartsItsOwnGroup()
    {
        var groups = RebasePlanRules.Groups(AllPick());
        Assert.Equal(["aaaaaaa", "bbbbbbb", "ccccccc", "ddddddd"], groups.Select(group => group.Head.Commit.ShortId));
        Assert.All(groups, group => Assert.Empty(group.Members));
    }

    [Fact]
    public void SquashAndFixupJoinThePreviousKeptCommitAcrossDrops()
    {
        var groups = RebasePlanRules.Groups(Plan((One, A.Pick), (Two, A.Drop), (Three, A.Squash), (Four, A.Fixup)));
        var group = Assert.Single(groups);
        Assert.Equal(One, group.Head.Commit);
        Assert.Equal([Three, Four], group.Members.Select(member => member.Commit));
    }

    [Fact]
    public void ALeadingSquashFormsNoGroup()
    {
        var groups = RebasePlanRules.Groups(Plan((One, A.Squash), (Two, A.Pick)));
        Assert.Equal([Two], groups.Select(group => group.Head.Commit));
    }

    [Fact]
    public void SquashIsRefusedOnTheFirstKeptRowOnly()
    {
        var steps = Plan((One, A.Drop), (Two, A.Pick), (Three, A.Pick));
        Assert.NotNull(RebasePlanRules.JoinProblem(steps, 0));
        Assert.NotNull(RebasePlanRules.JoinProblem(steps, 1));
        Assert.Null(RebasePlanRules.JoinProblem(steps, 2));
    }

    [Fact]
    public void GroupStartedByIsNullForMembersAndDrops()
    {
        var steps = Plan((One, A.Pick), (Two, A.Squash), (Three, A.Drop));
        Assert.Equal(One, RebasePlanRules.GroupStartedBy(steps, 0)!.Head.Commit);
        Assert.Null(RebasePlanRules.GroupStartedBy(steps, 1));
        Assert.Null(RebasePlanRules.GroupStartedBy(steps, 2));
    }

    // ------------------------------------------------------------------ Messages of a group

    [Fact]
    public void SquashJoinsTheMessagesAsGitDoesAndFixupAddsNothing()
    {
        var first = C("1111111", "Add login\n\nWith a form.");
        var second = C("2222222", "Validate input");
        var third = C("3333333", "typo");
        var group = RebasePlanRules.Groups(Plan((first, A.Pick), (second, A.Squash), (third, A.Fixup))).Single();
        Assert.True(group.EditsMessage);
        Assert.Equal("Add login\n\nWith a form.\n\nValidate input\n", group.DefaultMessage);
        Assert.True(group.NeedsNewMessage);
    }

    [Fact]
    public void AWrittenMessageReplacesTheDefaultWhenTheGroupEditsItsMessage()
    {
        RebasePlanStep[] steps = [new(One, A.Pick, "Written"), new(Two, A.Squash)];
        Assert.Equal("Written\n", RebasePlanRules.Groups(steps).Single().Message);
    }

    [Fact]
    public void AWrittenMessageIsIgnoredOnAPlainPickWithOnlyFixups()
    {
        RebasePlanStep[] steps = [new(One, A.Pick, "Stale text"), new(Two, A.Fixup)];
        var group = RebasePlanRules.Groups(steps).Single();
        Assert.False(group.EditsMessage);
        Assert.Equal("First\n", group.Message);
        Assert.False(group.NeedsNewMessage);
    }

    [Fact]
    public void ARewordThatKeepsTheMessageNeedsNoNewCommit()
    {
        RebasePlanStep[] steps = [new(One, A.Reword, "First  \r\n\r\n"), new(Two)];
        Assert.False(RebasePlanRules.Groups(steps)[0].NeedsNewMessage);
        Assert.Equal("The plan does not change anything yet. Choose an action or move a commit.", Preview([.. steps, new(Three), new(Four)]).Problem);
    }

    // ------------------------------------------------------------------ Preview

    [Fact]
    public void AnUntouchedPlanOnTheSameBaseIsRefused()
    {
        var preview = Preview(AllPick());
        Assert.False(preview.CanStart);
        Assert.Equal(0, preview.Rewritten);
        Assert.All(preview.Commits, commit => Assert.False(commit.IsRewritten));
    }

    [Fact]
    public void AnUntouchedPlanOntoANewBaseRewritesEverything()
    {
        var preview = Preview(AllPick(), baseUnchanged: false);
        Assert.True(preview.CanStart);
        Assert.Equal(4, preview.Rewritten);
    }

    [Fact]
    public void ReorderingRewritesFromTheFirstMovedCommit()
    {
        var preview = Preview(Plan((One, A.Pick), (Three, A.Pick), (Two, A.Pick), (Four, A.Pick)));
        Assert.True(preview.CanStart);
        Assert.Equal(3, preview.Rewritten);
        Assert.Equal(["First", "Third", "Second", "Fourth"], preview.Commits.Select(commit => commit.Subject));
        Assert.Equal([false, true, true, true], preview.Commits.Select(commit => commit.IsRewritten));
    }

    [Fact]
    public void DroppingTheLastCommitRewritesNothing()
    {
        var preview = Preview(Plan((One, A.Pick), (Two, A.Pick), (Three, A.Pick), (Four, A.Drop)));
        Assert.True(preview.CanStart);
        Assert.Equal((0, 1), (preview.Rewritten, preview.Dropped));
        Assert.Equal("3 commits afterwards · 0 rewritten · 1 dropped", preview.Summary);
    }

    [Fact]
    public void DroppingTheFirstCommitRewritesEveryLaterOne()
    {
        var preview = Preview(Plan((One, A.Drop), (Two, A.Pick), (Three, A.Pick), (Four, A.Pick)));
        Assert.Equal(3, preview.Rewritten);
    }

    [Fact]
    public void ASquashShowsWhichCommitsMakeTheResult()
    {
        var preview = Preview(Plan((One, A.Pick), (Two, A.Squash), (Three, A.Fixup), (Four, A.Pick)));
        Assert.Equal(["aaaaaaa + bbbbbbb + ccccccc", "ddddddd"], preview.Commits.Select(commit => commit.SourcesText));
        Assert.Equal(2, preview.Rewritten);
    }

    [Fact]
    public void ARewordShowsTheNewSubject()
    {
        RebasePlanStep[] steps = [new(One), new(Two, A.Reword, "Better second\n\nbody"), new(Three), new(Four)];
        var preview = Preview(steps);
        Assert.Equal("Better second", preview.Commits[1].Subject);
        Assert.Equal(3, preview.Rewritten);
    }

    [Fact]
    public void PushedCommitsThatAreRewrittenAskForAForcePush()
    {
        var pushedOne = One with { IsPushed = true };
        var pushedTwo = Two with { IsPushed = true };
        RebasePlanCommit[] original = [pushedOne, pushedTwo, Three, Four];
        var preview = Preview([new(pushedOne), new(pushedTwo), new(Four), new(Three)], original: original);
        Assert.False(preview.NeedsForcePush);
        preview = Preview([new(pushedOne), new(Three), new(pushedTwo), new(Four)], original: original);
        Assert.True(preview.NeedsForcePush);
        Assert.Equal([pushedTwo], preview.PushedRewritten);
        Assert.Contains(preview.Warnings, warning => warning.Contains("force push", StringComparison.Ordinal));
    }

    [Fact]
    public void ADroppedPushedCommitAlsoAsksForAForcePush()
    {
        var pushed = Four with { IsPushed = true };
        var preview = Preview([new(One), new(Two), new(Three), new(pushed, A.Drop)], original: [One, Two, Three, pushed]);
        Assert.True(preview.NeedsForcePush);
    }

    [Fact]
    public void AMergeCommitInTheRangeIsRefusedWithTheCommandLineAdvice()
    {
        var merge = C("eeeeeee", "Merge branch 'x'", parents: 2);
        var preview = Preview([new(One), new(merge), new(Two, A.Drop)], original: [One, merge, Two]);
        Assert.False(preview.CanStart);
        Assert.Contains("--rebase-merges", preview.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void DroppingEveryCommitIsRefused() =>
        Assert.Contains("Every commit is dropped", Preview(Plan((One, A.Drop), (Two, A.Drop), (Three, A.Drop), (Four, A.Drop))).Problem, StringComparison.Ordinal);

    [Theory]
    [InlineData(A.Squash, "squash")]
    [InlineData(A.Fixup, "fix up")]
    public void JoiningTheFirstKeptCommitIsRefused(A action, string verb)
    {
        var preview = Preview(Plan((One, A.Drop), (Two, action), (Three, A.Pick), (Four, A.Pick)));
        Assert.Equal($"bbbbbbb has no earlier commit to {verb} into. Pick it, or move it below another commit.", preview.Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n  \n")]
    public void AnEmptyRewordIsRefused(string message)
    {
        var preview = Preview([new(One), new(Two, A.Reword, message), new(Three), new(Four)]);
        Assert.Equal("The message for bbbbbbb is empty. Write one.", preview.Problem);
    }

    [Fact]
    public void AnEmptySquashMessageIsRefused()
    {
        var preview = Preview([new(One, A.Pick, " "), new(Two, A.Squash), new(Three), new(Four)]);
        Assert.Equal("The message for aaaaaaa is empty. Write one.", preview.Problem);
    }

    [Fact]
    public void UncommittedChangesNeedTheStashChoice()
    {
        var steps = Plan((One, A.Pick), (Two, A.Drop), (Three, A.Pick), (Four, A.Pick));
        Assert.Contains("uncommitted changes", Preview(steps, dirty: true).Problem, StringComparison.Ordinal);
        var stashed = Preview(steps, dirty: true, autostash: true);
        Assert.True(stashed.CanStart);
        Assert.Contains(stashed.Warnings, warning => warning.Contains("stashed first", StringComparison.Ordinal));
    }

    [Fact]
    public void NoCommitsIsRefused() => Assert.Contains("no commits", Preview([], original: []).Problem, StringComparison.Ordinal);

    [Fact]
    public void CommitsAlreadyOnTheTargetAreExplained()
    {
        var applied = Two with { IsOnTarget = true };
        var preview = Preview([new(One), new(applied, A.Drop)], baseUnchanged: false, original: [One, applied]);
        Assert.Contains(preview.Warnings, warning => warning.StartsWith("1 commit is already on the target", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryProblemIsListedInPlanOrder()
    {
        var preview = Preview([new(One, A.Squash), new(Two, A.Reword, ""), new(Three), new(Four)], dirty: true);
        Assert.Equal(3, preview.Problems.Count);
        Assert.StartsWith("aaaaaaa has no earlier commit", preview.Problems[0], StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ Todo

    [Fact]
    public void TheTodoPicksInPlanOrderAndListsDropsLast()
    {
        var todo = RebasePlanRules.Todo(Plan((Three, A.Pick), (One, A.Drop), (Two, A.Pick), (Four, A.Pick)));
        Assert.Equal(
            $"pick {Three.Id} Third\npick {Two.Id} Second\npick {Four.Id} Fourth\ndrop {One.Id} First\n",
            RebasePlanRules.TodoText(todo));
    }

    [Fact]
    public void ARewordPicksACopyCarryingTheNewMessage()
    {
        var todo = RebasePlanRules.Todo([new(One), new(Two, A.Reword, "New\r\n\r\n# kept\r\n")]);
        Assert.Equal(RebasePlanTodoVerb.Pick, todo[1].Verb);
        Assert.Equal("New\n\n# kept\n", todo[1].Message);
        Assert.Null(todo[0].Message);
        Assert.Equal($"pick {One.Id} First\npick COPY Second\n", RebasePlanRules.TodoText(todo, line => line.Message is null ? line.Commit.Id : "COPY"));
    }

    [Fact]
    public void ASquashEndsWithFixupDashCAndTheJoinedMessage()
    {
        var todo = RebasePlanRules.Todo(Plan((One, A.Pick), (Two, A.Squash), (Three, A.Squash)));
        Assert.Equal([RebasePlanTodoVerb.Pick, RebasePlanTodoVerb.Fixup, RebasePlanTodoVerb.FixupWithMessage], todo.Select(line => line.Verb));
        Assert.Equal("First\n\nSecond\n\nThird\n", todo[2].Message);
        Assert.Equal($"pick {One.Id} First\nfixup {Two.Id} Second\nfixup -C COPY Third\n", RebasePlanRules.TodoText(todo, line => line.Message is null ? line.Commit.Id : "COPY"));
    }

    [Fact]
    public void FixupsAloneKeepTheFirstMessageWithoutACopy()
    {
        var todo = RebasePlanRules.Todo(Plan((One, A.Pick), (Two, A.Fixup), (Three, A.Fixup)));
        Assert.Equal([RebasePlanTodoVerb.Pick, RebasePlanTodoVerb.Fixup, RebasePlanTodoVerb.Fixup], todo.Select(line => line.Verb));
        Assert.All(todo, line => Assert.Null(line.Message));
    }

    [Fact]
    public void ARewordWithFixupsPutsTheMessageOnTheLastFixup()
    {
        var todo = RebasePlanRules.Todo([new(One, A.Reword, "Renamed"), new(Two, A.Fixup)]);
        Assert.Equal([RebasePlanTodoVerb.Pick, RebasePlanTodoVerb.FixupWithMessage], todo.Select(line => line.Verb));
        Assert.Null(todo[0].Message);
        Assert.Equal("Renamed\n", todo[1].Message);
    }

    // ------------------------------------------------------------------ Autosquash

    [Fact]
    public void AutoSquashMovesAFixupUnderItsTarget()
    {
        var fix = C("fffffff", "fixup! First");
        var steps = RebasePlanRules.AutoSquash([new(One), new(Two), new(fix)]);
        Assert.Equal([One, fix, Two], steps.Select(step => step.Commit));
        Assert.Equal([A.Pick, A.Fixup, A.Pick], steps.Select(step => step.Action));
    }

    [Fact]
    public void AutoSquashSetsSquashForASquashCommit()
    {
        var squash = C("fffffff", "squash! Second");
        var steps = RebasePlanRules.AutoSquash([new(One), new(Two), new(Three), new(squash)]);
        Assert.Equal([One, Two, squash, Three], steps.Select(step => step.Commit));
        Assert.Equal(A.Squash, steps[2].Action);
    }

    [Fact]
    public void AutoSquashKeepsSeveralFixupsForOneTargetInTheirOrder()
    {
        var a = C("fffffff", "fixup! First");
        var b = C("9999999", "squash! First");
        var steps = RebasePlanRules.AutoSquash([new(One), new(Two), new(a), new(Three), new(b)]);
        Assert.Equal([One, a, b, Two, Three], steps.Select(step => step.Commit));
        Assert.Equal([A.Pick, A.Fixup, A.Squash, A.Pick, A.Pick], steps.Select(step => step.Action));
    }

    [Fact]
    public void AutoSquashFollowsRepeatedPrefixesToTheRealTarget()
    {
        var fix = C("fffffff", "fixup! fixup! First");
        Assert.Equal(("First", A.Fixup), RebasePlanRules.AutoSquashTarget(fix.Subject));
        Assert.Equal([One, fix, Two], RebasePlanRules.AutoSquash([new(One), new(Two), new(fix)]).Select(step => step.Commit));
    }

    [Fact]
    public void AutoSquashMatchesAnIdPrefix()
    {
        var fix = C("fffffff", "fixup! bbbbbbb");
        Assert.Equal([One, Two, fix, Three], RebasePlanRules.AutoSquash([new(One), new(Two), new(Three), new(fix)]).Select(step => step.Commit));
    }

    [Fact]
    public void AutoSquashMatchesASubjectPrefix()
    {
        var target = C("1111111", "Add the login form with validation");
        var fix = C("fffffff", "fixup! Add the login form");
        Assert.Equal([target, fix, One], RebasePlanRules.AutoSquash([new(target), new(One), new(fix)]).Select(step => step.Commit));
    }

    [Fact]
    public void AutoSquashLeavesAFixupWithoutAnEarlierTarget()
    {
        var fix = C("fffffff", "fixup! Fourth");
        var steps = RebasePlanRules.AutoSquash([new(fix), new(One), new(Four)]);
        Assert.Equal([fix, One, Four], steps.Select(step => step.Commit));
        Assert.Equal(A.Pick, steps[0].Action);
    }

    [Theory]
    [InlineData("Plain subject")]
    [InlineData("fixup!")]
    [InlineData("fixup! ")]
    [InlineData("amend! First")]
    public void OnlyFixupAndSquashSubjectsNameATarget(string subject) => Assert.Null(RebasePlanRules.AutoSquashTarget(subject));

    // ------------------------------------------------------------------ Text

    [Fact]
    public void NormalizeKeepsHashLinesAndTidiesTheEnds() =>
        Assert.Equal("Title \"q\"\n\n# not a comment\nbody\n", RebasePlanText.Normalize("\r\n\r\nTitle \"q\"  \r\n\r\n# not a comment\r\nbody\t\r\n\r\n"));

    [Fact]
    public void NormalizeLeavesNothingForBlankText() => Assert.Equal("", RebasePlanText.Normalize(" \n\t\r\n"));

    [Fact]
    public void JoinPutsOneBlankLineBetweenMessagesAndSkipsEmptyOnes() =>
        Assert.Equal("One\n\nTwo\nmore\n", RebasePlanText.Join(["One\n\n", "", "Two\nmore"]));

    [Fact]
    public void TheSubjectIsTheFirstNonBlankLine() => Assert.Equal("Real subject", RebasePlanText.Subject("\n  \n  Real subject  \nbody"));

    [Fact]
    public void TheCommentCharIsOneNoMessageLineStartsWith()
    {
        Assert.Equal('#', RebasePlanText.CommentCharFor(["Plain\n\n body # not at the start"]));
        Assert.Equal(';', RebasePlanText.CommentCharFor(["Subject\r\n\r\n# hash line"]));
        Assert.Equal('@', RebasePlanText.CommentCharFor(["# one", "; two"]));
    }

    [Fact]
    public void TheSequenceEditorEscapesWhatIsSpecialInDoubleQuotes() =>
        Assert.Equal("cat \"/tmp/a \\\"b\\\" \\$c \\`d\\` \\\\e é/git-rebase-todo\" >", RebasePlanText.SequenceEditor("/tmp/a \"b\" $c `d` \\e é/git-rebase-todo", windows: false));

    [Fact]
    public void TheSequenceEditorUsesForwardSlashesOnWindows() =>
        Assert.Equal("cat \"C:/Users/Zoë Smith/AppData/Local/Temp/x/git-rebase-todo\" >", RebasePlanText.SequenceEditor(@"C:\Users\Zoë Smith\AppData\Local\Temp\x\git-rebase-todo", windows: true));

    // ------------------------------------------------------------------ Parsing

    [Fact]
    public void ParseLogReadsEveryFieldAndKeepsTheWholeMessage()
    {
        var text = "\x1e" + new string('a', 40) + "\0aaaaaaa\0Zoë\02026-01-02T03:04:05+01:00\0" + new string('9', 40) + "\0>\0Subject \"x\"\n\n# hash line\n\n"
                 + "\x1e" + new string('b', 40) + "\0bbbbbbb\0Ada\02026-01-03T00:00:00+00:00\0" + new string('1', 40) + " " + new string('2', 40) + "\0=\0Merge\n\n";
        var commits = RebasePlanParsing.ParseLog(text);
        Assert.Equal(2, commits.Count);
        Assert.Equal(("aaaaaaa", "Zoë", "Subject \"x\"", "Subject \"x\"\n\n# hash line\n", 1, false), (commits[0].ShortId, commits[0].Author, commits[0].Subject, commits[0].Message, commits[0].ParentCount, commits[0].IsOnTarget));
        Assert.True(commits[1].IsMerge);
        Assert.True(commits[1].IsOnTarget);
    }

    [Fact]
    public void ParseLogReadsARootCommitWithoutParents()
    {
        var commit = RebasePlanParsing.ParseLog("\x1e" + new string('a', 40) + "\0aaaaaaa\0Ada\0date\0\0>\0Root\n").Single();
        Assert.Equal(0, commit.ParentCount);
        Assert.False(commit.IsMerge);
    }

    private static Func<string, string?> Files(params (string Name, string Text)[] files) =>
        name => files.FirstOrDefault(file => file.Name == name).Text;

    [Fact]
    public void ParseProgressReadsTheInteractiveStateFolder()
    {
        var progress = RebasePlanParsing.ParseProgress(Files(("head-name", "refs/heads/feature/x\n"), ("onto", "ONTO\n"), ("orig-head", "ORIG\n"),
            ("done", "pick 111 One\n# comment\nfixup -C 222 Two\n"), ("msgnum", "2\n"), ("end", "5\n"), ("autostash", "STASH\n")), interactive: true);
        Assert.Equal(new RebasePlanProgress("feature/x", "ONTO", "ORIG", "fixup", "222", 2, 5, true, true), progress);
    }

    [Fact]
    public void ParseProgressCountsTheListsWhenGitLeftNoCounters()
    {
        var progress = RebasePlanParsing.ParseProgress(Files(("head-name", "detached HEAD"), ("done", "p 111 One\ns 222 Two\n"), ("git-rebase-todo", "# c\npick 333\n\nd 444\n")), interactive: true);
        Assert.Null(progress.Branch);
        Assert.Equal(("squash", "222", 2, 4), (progress.StoppedVerb, progress.StoppedId, progress.Done, progress.Total));
    }

    [Fact]
    public void ParseProgressReadsTheApplyStateFolder()
    {
        var progress = RebasePlanParsing.ParseProgress(Files(("head-name", "refs/heads/main"), ("next", "3"), ("last", "4"), ("original-commit", "abc")), interactive: false);
        Assert.Equal(("main", null, "abc", 3, 4, false), (progress.Branch, progress.StoppedVerb, progress.StoppedId, progress.Done, progress.Total, progress.IsInteractive));
    }

    [Fact]
    public void LastCommandHasNoCommitForBreakOrExec()
    {
        Assert.Equal(("break", null), RebasePlanParsing.LastCommand("pick 1\nb\n"));
        Assert.Equal(("exec", null), RebasePlanParsing.LastCommand("x make test\n"));
        Assert.Equal((null, null), RebasePlanParsing.LastCommand(null));
    }

    [Fact]
    public void CommandIdsSkipOptionsAndCommandsWithoutCommits() =>
        Assert.Equal(["111", "222", "333"], RebasePlanParsing.CommandIds("pick 111 One\n# 999\nexec make\nfixup -C 222 Two\nbreak\nd 333\nlabel onto\n"));

    [Fact]
    public void TheStopSaysWhatToDoForEachKind()
    {
        var progress = new RebasePlanProgress("main", null, null, "pick", "1234567890", 2, 3, true, false);
        Assert.Equal("Git stopped at 1234567 \u201cSubject\u201d: 2 files have conflicts. Resolve and stage them, then Continue. Or skip this commit, or abort to put the branch back as it was.",
            new RebasePlanStop(progress, RebasePlanStopKind.Conflict, "Subject", ["a", "b"]).Description);
        Assert.StartsWith("Git applied 1234567 \u201cSubject\u201d but could not commit it", new RebasePlanStop(progress, RebasePlanStopKind.CommitFailed, "Subject", []).Description, StringComparison.Ordinal);
        Assert.Equal("Step 2 of 3", new RebasePlanStop(progress, RebasePlanStopKind.Paused, null, []).StepText);
        Assert.StartsWith("The rebase is paused at a commit", new RebasePlanStop(progress with { StoppedId = null }, RebasePlanStopKind.Paused, null, []).Description, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ Onto choices

    private static RebasePlanRepository Repository(string? branch, string? upstream, string? defaultBranch) =>
        new("root", branch, "HEAD", upstream, defaultBranch, ["main", "feature", "topic"], ["origin/main", "origin/topic"], 10, false, null, null);

    [Fact]
    public void OntoStartsWithTheUpstreamThenTheDefaultBranchThenTheRestThenLastCommits()
    {
        var choices = Repository("topic", "origin/topic", "origin/main").OntoChoices;
        Assert.Equal(["origin/topic (upstream)", "origin/main (default branch)", "main", "feature", "The last N commits"], choices.Select(choice => choice.Label));
        Assert.True(choices[^1].IsLastCommits);
    }

    [Fact]
    public void WithoutAnUpstreamTheDefaultBranchIsTheDefault() =>
        Assert.Equal("main", Repository("topic", null, "main").DefaultOnto.Ref);

    [Fact]
    public void OnTheDefaultBranchItselfWithNothingElseTheLastCommitsAreTheDefault()
    {
        var repository = new RebasePlanRepository("root", "main", "HEAD", null, "main", ["main"], [], 10, false, null, null);
        Assert.True(repository.DefaultOnto.IsLastCommits);
    }
}
