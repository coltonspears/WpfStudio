using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Partial staging, discard plans, stashes, refs and the commands the Git pane builds, checked against real temporary repositories.
/// Git runs with a local identity and no signing; nothing global is changed.
/// </summary>
public sealed class GitParityTests
{
    // ------------------------------------------------------------------ Partial patches

    [Fact]
    public void StagingSomeLinesPutsExactlyThoseLinesInTheIndex()
    {
        using var repo = Repo.Create();
        repo.Write("f.txt", Lines(1, 20));
        repo.Commit();
        // Two hunks: line 3 modified, a line added after 15, line 18 removed.
        var lines = Lines(1, 20).Split('\n').ToList();
        lines[2] = "three"; lines.Insert(15, "new after 15"); lines.RemoveAt(18);
        repo.Write("f.txt", string.Join('\n', lines));

        var file = GitPatch.Parse(repo.Diff("f.txt", staged: false)).Single();
        // Pick the addition "three" (new line 3) and the removal of 18 (old line 18) only, not the removal of old line 3.
        var selection = PatchSelection.Of([18], [3]);
        Assert.Null(GitPatch.Verify(file, selection));
        repo.Apply(GitPatch.Build(file, selection, reverse: false)!, "--cached");

        var cached = GitPatch.Parse(repo.Diff("f.txt", staged: true)).Single();
        Assert.Equal(["+three", "-18"], cached.Changes.Select(Describe));
        // The unpicked removal keeps "3", and the picked "three" follows it.
        Assert.Equal(Lines(1, 3) + "\nthree\n" + Lines(4, 17) + "\n" + Lines(19, 20), repo.Show(":f.txt").TrimEnd('\n'));
        // The working file is untouched.
        Assert.Equal(string.Join('\n', lines), repo.Read("f.txt"));
    }

    [Fact]
    public void SecondHunkHeadersAreRecomputedAfterAnUnpickedAddition()
    {
        using var repo = Repo.Create();
        repo.Write("f.txt", Lines(1, 30));
        repo.Commit();
        var lines = Lines(1, 30).Split('\n').ToList();
        lines.Insert(2, "added early a"); lines.Insert(3, "added early b");
        lines[26] = "changed late";
        repo.Write("f.txt", string.Join('\n', lines));
        var file = GitPatch.Parse(repo.Diff("f.txt", staged: false)).Single();
        Assert.Equal(2, file.Hunks.Count);
        var late = file.Changes.Where(line => line.Text.Contains("late", StringComparison.Ordinal) || line.Text == "25").ToList();
        var selection = PatchSelection.Of(late.Where(l => l.Kind == PatchLineKind.Removed).Select(l => l.OldLine!.Value), late.Where(l => l.Kind == PatchLineKind.Added).Select(l => l.NewLine!.Value));
        repo.Apply(GitPatch.Build(file, selection, reverse: false)!, "--cached");
        Assert.Equal(["-25", "+changed late"], GitPatch.Parse(repo.Diff("f.txt", staged: true)).Single().Changes.Select(Describe));
    }

    [Fact]
    public void CrlfLinesKeepTheirCarriageReturns()
    {
        using var repo = Repo.Create();
        repo.Run("config", "core.autocrlf", "false");
        repo.Write("w.cs", "one\r\ntwo\r\nthree\r\nfour\r\n");
        repo.Commit();
        repo.Write("w.cs", "one\r\nTWO\r\nthree\r\nFOUR\r\n");
        var file = GitPatch.Parse(repo.Diff("w.cs", staged: false)).Single();
        var picked = file.Changes.Where(line => line.Text.StartsWith("FOUR", StringComparison.Ordinal) || line.Text.StartsWith("four", StringComparison.Ordinal)).ToList();
        var selection = PatchSelection.Of(picked.Where(l => l.OldLine is not null).Select(l => l.OldLine!.Value), picked.Where(l => l.NewLine is not null).Select(l => l.NewLine!.Value));
        repo.Apply(GitPatch.Build(file, selection, reverse: false)!, "--cached");
        Assert.Equal("one\r\ntwo\r\nthree\r\nFOUR\r\n", repo.Show(":w.cs"));
    }

    [Fact]
    public void ALastLineWithoutABreakCanBeKeptWhileLinesAreAddedAfterIt()
    {
        using var repo = Repo.Create();
        repo.Write("n.txt", "a\nb");
        repo.Commit();
        repo.Write("n.txt", "a\nB\nc");
        var file = GitPatch.Parse(repo.Diff("n.txt", staged: false)).Single();
        // Only the addition of "c": "b" stays, and gains the line break the addition needs.
        var c = file.Changes.Single(line => line.Text == "c");
        repo.Apply(GitPatch.Build(file, PatchSelection.Of([], [c.NewLine!.Value]), reverse: false)!, "--cached");
        Assert.Equal("a\nb\nc", repo.Show(":n.txt"));

        // Unstaging the "c" line again from the staged diff (reverse) gives back the committed text exactly.
        var staged = GitPatch.Parse(repo.Diff("n.txt", staged: true)).Single();
        var stagedC = staged.Changes.Single(line => line.Text == "c");
        repo.Apply(GitPatch.Build(staged, PatchSelection.Of([], [stagedC.NewLine!.Value]), reverse: true)!, "--cached", "-R");
        Assert.Equal("a\nb\n", repo.Show(":n.txt"));
    }

    [Fact]
    public void ARemovedLastLineWithoutABreakCanBeUnstagedOnItsOwn()
    {
        using var repo = Repo.Create();
        repo.Write("x.txt", "keep\nx");
        repo.Commit();
        repo.Write("x.txt", "keep\na\n");
        repo.Run("add", "x.txt");
        var staged = GitPatch.Parse(repo.Diff("x.txt", staged: true)).Single();
        var x = staged.Changes.Single(line => line.Text == "x");
        // Restores "x" in the index while the staged "a" stays; "x" is still the last line, still without a break.
        repo.Apply(GitPatch.Build(staged, PatchSelection.Of([x.OldLine!.Value], []), reverse: true)!, "--cached", "-R");
        Assert.Equal("keep\na\nx", repo.Show(":x.txt"));
    }

    [Theory]
    [InlineData("x\ny\nz\n", "a", new[] { 1 }, new int[0], "x\ny\nz\na")]
    [InlineData("x\ny\nz\n", "a", new int[0], new[] { 2 }, "x\nz\n")]
    [InlineData("x\ny", "p\nq", new[] { 2 }, new[] { 2 }, "x\nq")]
    [InlineData("x\ny", "p\nq", new[] { 1 }, new int[0], "x\np\ny")]
    public void EveryMixOfPickedLinesAroundAMissingFinalBreakApplies(string before, string after, int[] added, int[] removed, string staged)
    {
        using var repo = Repo.Create();
        repo.Write("e.txt", before);
        repo.Commit();
        repo.Write("e.txt", after);
        var file = GitPatch.Parse(repo.Diff("e.txt", staged: false)).Single();
        repo.Apply(GitPatch.Build(file, PatchSelection.Of(removed, added), reverse: false)!, "--cached");
        Assert.Equal(staged, repo.Show(":e.txt"));
        // Whatever was staged, unstaging all of it again gives back the commit.
        var back = GitPatch.Parse(repo.Diff("e.txt", staged: true)).Single();
        repo.Apply(GitPatch.Build(back, PatchSelection.Of(back.Changes.Where(l => l.OldLine is not null).Select(l => l.OldLine!.Value), back.Changes.Where(l => l.NewLine is not null).Select(l => l.NewLine!.Value)), reverse: true)!, "--cached", "-R");
        Assert.Equal(before, repo.Show(":e.txt"));
    }

    [Fact]
    public void PartOfANewFileIsStagedAndPartOfAStagedNewFileIsUnstaged()
    {
        using var repo = Repo.Create();
        repo.Write("base.txt", "base\n");
        repo.Commit();
        repo.Write("new.txt", "1\n2\n3\n");
        repo.Run("add", "--intent-to-add", "--", "new.txt");
        var file = GitPatch.Parse(repo.Diff("new.txt", staged: false)).Single();
        Assert.True(file.IsNew);
        repo.Apply(GitPatch.Build(file, PatchSelection.Of([], [1, 3]), reverse: false)!, "--cached");
        Assert.Equal("1\n3\n", repo.Show(":new.txt"));

        var staged = GitPatch.Parse(repo.Diff("new.txt", staged: true)).Single();
        Assert.True(staged.IsNew);
        // Unstaging line "1" only leaves a new file of "3"; unstaging the rest removes it from the index.
        repo.Apply(GitPatch.Build(staged, PatchSelection.Of([], [1]), reverse: true)!, "--cached", "-R");
        Assert.Equal("3\n", repo.Show(":new.txt"));
        staged = GitPatch.Parse(repo.Diff("new.txt", staged: true)).Single();
        repo.Apply(GitPatch.Build(staged, PatchSelection.Of([], [1]), reverse: true)!, "--cached", "-R");
        Assert.Equal("?? new.txt", repo.Run("status", "--porcelain", "--", "new.txt").Trim());
    }

    [Fact]
    public void PartOfADeletedFileIsStagedAsAModification()
    {
        using var repo = Repo.Create();
        repo.Write("gone.txt", "1\n2\n3\n");
        repo.Commit();
        File.Delete(repo.Path("gone.txt"));
        var file = GitPatch.Parse(repo.Diff("gone.txt", staged: false)).Single();
        Assert.True(file.IsDeleted);
        repo.Apply(GitPatch.Build(file, PatchSelection.Of([2], []), reverse: false)!, "--cached");
        Assert.Equal("1\n3\n", repo.Show(":gone.txt"));
        file = GitPatch.Parse(repo.Diff("gone.txt", staged: false)).Single();
        repo.Apply(GitPatch.Build(file, PatchSelection.Of([1, 2], []), reverse: false)!, "--cached");
        Assert.Equal("D  gone.txt", repo.Run("status", "--porcelain", "--", "gone.txt").Trim());
    }

    [Fact]
    public void DiscardingSomeLinesChangesOnlyThoseLinesInTheWorkingFile()
    {
        using var repo = Repo.Create();
        repo.Write("d.txt", Lines(1, 12));
        repo.Commit();
        var lines = Lines(1, 12).Split('\n').ToList();
        lines[1] = "TWO"; lines[9] = "TEN";
        repo.Write("d.txt", string.Join('\n', lines));
        var file = GitPatch.Parse(repo.Diff("d.txt", staged: false)).Single();
        var ten = file.Changes.Where(line => line.Text is "10" or "TEN").ToList();
        var selection = PatchSelection.Of(ten.Where(l => l.OldLine is not null).Select(l => l.OldLine!.Value), ten.Where(l => l.NewLine is not null).Select(l => l.NewLine!.Value));
        repo.Apply(GitPatch.Build(file, selection, reverse: true)!, "-R");
        lines[9] = "10";
        Assert.Equal(string.Join('\n', lines), repo.Read("d.txt"));
        Assert.Equal(Lines(1, 12), repo.Show(":d.txt").TrimEnd('\n'));
    }

    [Fact]
    public void BytesOutsideUtf8SurviveTheRoundTrip()
    {
        using var repo = Repo.Create();
        var latin = Encoding.Latin1;
        repo.WriteBytes("cp.txt", latin.GetBytes("caf\u00e9\nna\u00efve\n"));
        repo.Commit();
        repo.WriteBytes("cp.txt", latin.GetBytes("caf\u00e9!\nna\u00efve!\n"));
        var file = GitPatch.Parse(repo.Diff("cp.txt", staged: false)).Single();
        var first = file.Changes.Where(line => line.OldLine == 1 || line.NewLine == 1).ToList();
        var selection = PatchSelection.Of(first.Where(l => l.OldLine is not null).Select(l => l.OldLine!.Value), first.Where(l => l.NewLine is not null).Select(l => l.NewLine!.Value));
        repo.Apply(GitPatch.Build(file, selection, reverse: false)!, "--cached");
        Assert.Equal(latin.GetBytes("caf\u00e9!\nna\u00efve\n"), repo.ShowBytes(":cp.txt"));
    }

    [Fact]
    public void ASelectionThatNoLongerMatchesGitsDiffIsRefused()
    {
        using var repo = Repo.Create();
        repo.Write("s.txt", "a\nb\n");
        repo.Commit();
        repo.Write("s.txt", "a\nB\n");
        var file = GitPatch.Parse(repo.Diff("s.txt", staged: false)).Single();
        Assert.Null(GitPatch.Verify(file, new(new Dictionary<int, string?> { [2] = "b" }, new Dictionary<int, string?> { [2] = "B" })));
        Assert.NotNull(GitPatch.Verify(file, new(new Dictionary<int, string?>(), new Dictionary<int, string?> { [2] = "something else" })));
        Assert.NotNull(GitPatch.Verify(file, PatchSelection.Of([1], [])));
        Assert.NotNull(GitPatch.Verify(file, PatchSelection.Of([], [])));
        Assert.Null(GitPatch.Build(file, PatchSelection.Of([1], []), reverse: false));
    }

    // ------------------------------------------------------------------ Names

    [Theory]
    [InlineData("feature/login", true)]
    [InlineData("fix-123", true)]
    [InlineData("release/v1.2", true)]
    [InlineData("caf\u00e9", true)]
    [InlineData("has space", false)]
    [InlineData("a..b", false)]
    [InlineData("-leading", false)]
    [InlineData("trailing/", false)]
    [InlineData("/leading", false)]
    [InlineData("double//slash", false)]
    [InlineData("ends.", false)]
    [InlineData("x.lock", false)]
    [InlineData("dir/.hidden", false)]
    [InlineData("a@{b", false)]
    [InlineData("@", false)]
    [InlineData("what?", false)]
    [InlineData("star*", false)]
    [InlineData("tilde~1", false)]
    [InlineData("caret^", false)]
    [InlineData("colon:x", false)]
    [InlineData("back\\slash", false)]
    [InlineData("bracket[", false)]
    [InlineData("HEAD", false)]
    public void RefNameRulesAgreeWithGit(string name, bool valid)
    {
        using var repo = Repo.Create();
        Assert.Equal(valid, GitRefNameRules.Problem(name) is null);
        // Git agrees, except for HEAD and "@", which check-ref-format --branch reads as the current branch but git branch refuses.
        if (name is not ("HEAD" or "@")) Assert.Equal(valid, repo.TryRun("check-ref-format", "--branch", name));
    }

    [Fact]
    public void ANameInUseIsRefusedWhateverItsCase()
    {
        Assert.Contains("already exists", GitRefNameRules.Problem("Main", ["main"]));
        Assert.Contains("tag", GitRefNameRules.Problem("", kind: "tag"));
        Assert.Null(GitRefNameRules.Problem("other", ["main"]));
    }

    // ------------------------------------------------------------------ Stashes and refs

    [Fact]
    public void StashListReadsMessagesBranchesAndFiles()
    {
        using var repo = Repo.Create();
        repo.Write("a.txt", "a\n"); repo.Write("b.txt", "b\n");
        repo.Commit();
        repo.Write("a.txt", "a2\n"); repo.Write("b.txt", "b2\n");
        repo.Run(GitWorkflow.StashPush("Half done login", includeUntracked: false, keepIndex: false));
        repo.Write("a.txt", "a3\n");
        repo.Run("stash", "push");
        var stashes = GitStashes.Parse(repo.Run("stash", "list", GitStashes.ListFormat, "--name-only", "--diff-merges=first-parent"));
        Assert.Equal(2, stashes.Count);
        Assert.Equal("stash@{0}", stashes[0].Selector);
        Assert.StartsWith("Work in progress", stashes[0].Message);
        Assert.Equal(["a.txt"], stashes[0].Files);
        Assert.Equal("Half done login", stashes[1].Message);
        Assert.Equal("main", stashes[1].Branch);
        Assert.Equal(["a.txt", "b.txt"], stashes[1].Files);
        Assert.Equal(40, stashes[1].Id.Length);
        Assert.Equal("stash@{1}", GitWorkflow.RequireStash(stashes[1].Selector));
        Assert.Throws<ArgumentException>(() => GitWorkflow.RequireStash("--all"));
        Assert.Throws<ArgumentException>(() => GitWorkflow.RequireStash("stash@{}"));
    }

    [Fact]
    public void TheNewFilesOfAStashAreCountedWithItsOthers()
    {
        using var repo = Repo.Create();
        repo.Write("a.txt", "a\n");
        repo.Commit();
        repo.Write("a.txt", "a2\n");
        repo.Run(GitWorkflow.StashPush("tracked", includeUntracked: false, keepIndex: false));
        repo.Write("new.txt", "new\n");
        repo.Run(GitWorkflow.StashPush("only new", includeUntracked: true, keepIndex: false));
        repo.Write("a.txt", "a3\n");
        repo.Write("other.txt", "other\n");
        repo.Run(GitWorkflow.StashPush("both", includeUntracked: true, keepIndex: false));
        var stashes = GitStashes.Parse(repo.Run("stash", "list", GitStashes.ListFormat, "--name-only", "--diff-merges=first-parent"));
        Assert.Equal([true, true, false], stashes.Select(stash => stash.NewFilesId is not null));
        string listed = string.Concat(stashes.Where(stash => stash.NewFilesId is not null).Select(stash => repo.Run("diff-tree", "--root", "-r", "--name-only", stash.NewFilesId!)));
        stashes = GitStashes.WithNewFiles(stashes, listed);
        Assert.Equal(["2 files, 1 new", "1 file, new", "1 file"], stashes.Select(stash => stash.FilesText));
        Assert.Equal(["a.txt", "other.txt"], stashes[0].Files);
    }

    [Fact]
    public void StashPushKeepsTheIndexAndTakesUntrackedFilesWhenAsked()
    {
        using var repo = Repo.Create();
        repo.Write("a.txt", "a\n");
        repo.Commit();
        repo.Write("a.txt", "staged\n"); repo.Run("add", "a.txt");
        repo.Write("loose.txt", "loose\n");
        repo.Run(GitWorkflow.StashPush("both", includeUntracked: true, keepIndex: true));
        Assert.False(File.Exists(repo.Path("loose.txt")));
        Assert.Equal("staged\n", repo.Show(":a.txt"));
        repo.Run("stash", "pop");
        Assert.True(File.Exists(repo.Path("loose.txt")));
    }

    [Fact]
    public void RefListReadsBranchesUpstreamsRemotesAndTags()
    {
        using var origin = Repo.Create();
        origin.Write("a.txt", "a\n");
        origin.Commit();
        using var clone = Repo.Clone(origin);
        clone.Run("switch", "-c", "feature/x");
        clone.Write("b.txt", "b\n"); clone.Commit("Second");
        clone.Run("branch", "--set-upstream-to=origin/main");
        clone.Run("tag", "v1");
        var refs = GitRefList.Parse(clone.Run("for-each-ref", GitRefList.Format, "refs/heads", "refs/remotes", "refs/tags"));
        var feature = refs.Single(r => r.Name == "feature/x");
        Assert.True(feature.IsHead); Assert.True(feature.IsLocal);
        Assert.Equal("origin/main", feature.Upstream);
        Assert.Equal("ahead 1", feature.Track);
        Assert.Equal("Second", feature.Subject);
        var remote = refs.Single(r => r.IsRemote);
        Assert.Equal(("origin/main", "origin", "main"), (remote.Name, remote.Remote, remote.RemoteBranch));
        Assert.DoesNotContain(refs, r => r.Name.EndsWith("HEAD", StringComparison.Ordinal));
        Assert.Equal("v1", refs.Single(r => r.IsTag).Name);
    }

    [Fact]
    public void NumstatCountsRenamesAndBinaryFiles()
    {
        var counts = GitRefList.ParseNumstat("3\t1\ta b.cs\0-\t-\tlogo.png\0" + "2\t0\t\0old.cs\0new.cs\0");
        Assert.Equal(4, counts["a b.cs"]);
        Assert.Equal(1, counts["logo.png"]);
        Assert.Equal(2, counts["new.cs"]);
    }

    // ------------------------------------------------------------------ Discard

    [Fact]
    public void DiscardPlanRestoresTrackedFilesAndRecyclesTheOnesThatWouldVanish()
    {
        using var repo = Repo.Create();
        foreach (var name in new[] { "working.txt", "both.txt", "staged.txt", "deleted.txt", "renamed.txt" }) repo.Write(name, name + "\n");
        repo.Commit();
        repo.Write("working.txt", "changed\n");
        repo.Write("both.txt", "staged\n"); repo.Run("add", "both.txt"); repo.Write("both.txt", "staged then working\n");
        repo.Write("staged.txt", "staged\n"); repo.Run("add", "staged.txt");
        repo.Run("rm", "--quiet", "deleted.txt");
        repo.Run("mv", "renamed.txt", "moved name.txt");
        repo.Write("added.txt", "added\n"); repo.Run("add", "added.txt");
        repo.Write("untracked.txt", "u\n");
        var changes = GitOutput.ParseStatus(repo.Run("status", "--porcelain=v1", "-z", "--untracked-files=all"));
        GitChange Change(string path) => changes.Single(change => change.Path == path);

        // Working changes only: both.txt keeps its staged version.
        var working = GitDiscardPlan.Create([(Change("working.txt"), false), (Change("both.txt"), false)], hasHead: true);
        Assert.Equal(["working.txt", "both.txt"], working.FromIndex);
        Assert.Contains("2 files", working.Describe(GitRefList.ParseNumstat(repo.Run("diff", "--numstat", "-z")), "the Recycle Bin"));
        RunPlan(repo, working);
        Assert.Equal("working.txt\n", repo.Read("working.txt"));
        Assert.Equal("staged\n", repo.Read("both.txt"));

        var all = GitDiscardPlan.Create(GitOutput.ParseStatus(repo.Run("status", "--porcelain=v1", "-z", "--untracked-files=all")).Select(change => (change, true)), hasHead: true);
        Assert.Equal(["added.txt", "moved name.txt", "untracked.txt"], all.Recycle.Order(StringComparer.Ordinal));
        Assert.Contains("renamed.txt", all.FromHead);
        Assert.Equal("4 files, 4 lines changed; 1 untracked file will be moved to the bin; 2 new files will be unstaged and moved to the bin.",
            all.Describe(new Dictionary<string, int> { ["both.txt"] = 2, ["staged.txt"] = 2 }, "the bin"));
        foreach (var path in all.Recycle) File.Move(repo.Path(path), repo.Path(path) + ".recycled");
        RunPlan(repo, all);
        Assert.Equal("", repo.Run("status", "--porcelain", "--untracked-files=no"));
        foreach (var name in new[] { "both.txt", "staged.txt", "deleted.txt", "renamed.txt" }) Assert.Equal(name + "\n", repo.Read(name));
    }

    [Fact]
    public void DiscardPlanInARepositoryWithoutCommitsOnlyUnstagesAndRecycles()
    {
        using var repo = Repo.Create();
        repo.Write("first.txt", "1\n"); repo.Run("add", "first.txt");
        var plan = GitDiscardPlan.Create(GitOutput.ParseStatus(repo.Run("status", "--porcelain=v1", "-z")).Select(change => (change, true)), hasHead: false);
        Assert.Equal(["first.txt"], plan.RemoveFromIndex);
        Assert.Equal(["first.txt"], plan.Recycle);
        Assert.Empty(plan.FromHead);
        RunPlan(repo, plan);
        Assert.Equal("?? first.txt", repo.Run("status", "--porcelain").Trim());
    }

    [Fact]
    public void ConflictedFilesAreNeverDiscarded()
    {
        var plan = GitDiscardPlan.Create([(new GitChange("c.txt", null, 'U', 'U'), true)], hasHead: true);
        Assert.True(plan.IsEmpty);
        Assert.Equal(["c.txt"], plan.Refused);
    }

    // ------------------------------------------------------------------ History

    [Fact]
    public void FixupFoldsStagedChangesIntoAnEarlierCommit()
    {
        using var repo = Repo.Create();
        repo.Write("a.txt", "a\n"); repo.Commit("First");
        repo.Write("b.txt", "b\n"); repo.Commit("Second");
        repo.Write("c.txt", "c\n"); repo.Commit("Third");
        var second = repo.Run("rev-parse", "HEAD~1").Trim();
        repo.Write("b.txt", "b fixed\n"); repo.Run("add", "b.txt");
        repo.Write("c.txt", "c unstaged\n");
        var (commit, rebase) = GitWorkflow.Fixup(second, isRoot: false);
        repo.Run(commit);
        repo.RunWithEditor(rebase);
        Assert.Equal("Third\nSecond\nFirst", repo.Run("log", "--format=%s").Trim());
        Assert.Equal("b fixed\n", repo.Show("HEAD~1:b.txt"));
        // The unstaged change survived the rebase (autostash).
        Assert.Equal("c unstaged\n", repo.Read("c.txt"));
    }

    [Fact]
    public void ResetAndSearchArgumentsAreWhatGitExpects()
    {
        using var repo = Repo.Create();
        repo.Write("a.txt", "alpha\n"); repo.Commit("Add alpha");
        repo.Run("mv", "a.txt", "renamed.txt"); repo.Commit("Rename");
        repo.Write("renamed.txt", "alpha\nbeta\n"); repo.Commit("Add beta");
        string Search(GitHistorySearchKind kind, string text) => repo.Run(["log", "--format=%s", .. GitWorkflow.HistorySearch(kind, text)]).Trim();
        Assert.Equal("Add beta\nRename\nAdd alpha", Search(GitHistorySearchKind.Path, "renamed.txt"));
        Assert.Equal("Add beta", Search(GitHistorySearchKind.Text, "beta"));
        Assert.Equal("Add alpha", Search(GitHistorySearchKind.Message, "ADD ALPHA"));
        Assert.Equal("Add beta\nRename\nAdd alpha", Search(GitHistorySearchKind.Author, "parity tester"));
        Assert.Empty(GitWorkflow.HistorySearch(GitHistorySearchKind.Loaded, "x"));

        var first = repo.Run("rev-list", "--max-parents=0", "HEAD").Trim();
        repo.Run(GitWorkflow.Reset(GitResetMode.Soft, first));
        Assert.Equal("Add alpha", repo.Run("log", "--format=%s").Trim());
        Assert.Contains("renamed.txt", repo.Run("diff", "--cached", "--name-only"));
        Assert.Throws<ArgumentException>(() => GitWorkflow.Reset(GitResetMode.Hard, "HEAD~1"));
        Assert.Equal(GitPullMode.Rebase, GitWorkflow.ParsePullMode(GitWorkflow.PullModeValue(GitPullMode.Rebase)));
        Assert.Equal(GitPullMode.FastForwardOnly, GitWorkflow.ParsePullMode(null));
    }

    // ------------------------------------------------------------------ Helpers

    private static void RunPlan(Repo repo, GitDiscardPlan plan)
    {
        foreach (var (arguments, paths) in plan.Commands()) repo.Run(arguments, string.Join('\0', paths));
    }

    private static string Describe(PatchLine line) => (line.Kind == PatchLineKind.Added ? "+" : "-") + line.Text;

    private static string Lines(int from, int to) => string.Join('\n', Enumerable.Range(from, to - from + 1));

    private sealed class Repo : IDisposable
    {
        private Repo(string root) => Root = root;
        public string Root { get; }
        public string Path(string name) => System.IO.Path.Combine(Root, name);

        public static Repo Create()
        {
            var repo = new Repo(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WpfStudio-GitParity-" + Guid.NewGuid().ToString("N"), "repo with spaces"));
            Directory.CreateDirectory(repo.Root);
            repo.Run("init", "--quiet", "--initial-branch=main");
            repo.Configure();
            return repo;
        }

        public static Repo Clone(Repo origin)
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(origin.Root)!, "clone");
            origin.Run("clone", "--quiet", origin.Root, root);
            var repo = new Repo(root);
            repo.Configure();
            return repo;
        }

        private void Configure()
        {
            Run("config", "user.name", "Parity tester");
            Run("config", "user.email", "parity@example.invalid");
            Run("config", "commit.gpgsign", "false");
            Run("config", "core.autocrlf", "false");
        }

        public void Write(string name, string text) => File.WriteAllText(Path(name), text);
        public void WriteBytes(string name, byte[] bytes) => File.WriteAllBytes(Path(name), bytes);
        public string Read(string name) => File.ReadAllText(Path(name));
        public void Commit(string message = "Commit") { Run("add", "--all"); Run("commit", "--quiet", "-m", message); }
        public string Diff(string path, bool staged) => Run(["diff", "--no-ext-diff", "--no-color", "--no-renames", .. staged ? new[] { "--cached" } : [], "--", path]);
        public string Show(string spec) => Run("show", spec);
        public byte[] ShowBytes(string spec) => Encoding.Latin1.GetBytes(Run("show", spec));
        public void Apply(string patch, params string[] options) => Run(["apply", "--whitespace=nowarn", .. options, "-"], patch);
        public bool TryRun(params string[] arguments) => Start(arguments, null, editor: false).ExitCode == 0;
        public string Run(params string[] arguments) => Run(arguments, null);
        public void RunWithEditor(string[] arguments)
        {
            var (code, output, error) = Start(arguments, null, editor: true);
            Assert.True(code == 0, output + error);
        }

        public string Run(string[] arguments, string? input)
        {
            var (code, output, error) = Start(arguments, input, editor: false);
            Assert.True(code == 0, $"git {string.Join(' ', arguments)} failed: {error}");
            return output;
        }

        /// <summary>Bytes in and out one character each (Latin-1), as the Git pane sends patches.</summary>
        private (int ExitCode, string Output, string Error) Start(string[] arguments, string? input, bool editor)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.Latin1, StandardInputEncoding = Encoding.Latin1, StandardErrorEncoding = Encoding.UTF8
            };
            // Stash uses pathspec magic of its own, which literal pathspecs break, as the Git pane knows.
            foreach (var argument in new[] { "-c", "core.quotepath=false" }.Concat(arguments[0] == "stash" ? [] : new[] { "--literal-pathspecs" }).Concat(arguments)) start.ArgumentList.Add(argument);
            if (editor) { start.Environment["GIT_EDITOR"] = ":"; start.Environment["GIT_SEQUENCE_EDITOR"] = ":"; }
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (input is not null) process.StandardInput.Write(input);
            process.StandardInput.Close();
            process.WaitForExit();
            return (process.ExitCode, output.Result, error.Result);
        }

        public void Dispose()
        {
            var container = System.IO.Path.GetDirectoryName(Root)!;
            if (!Directory.Exists(container)) return;
            foreach (var file in Directory.EnumerateFiles(container, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(container, recursive: true);
        }
    }
}
