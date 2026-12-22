using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

/// <summary>The worktree list parser, the new-worktree plan and its checks, and the argument lists, without running Git.</summary>
public sealed class GitWorktreeTests
{
    private const string Sha1 = "1a2b3c4d5e6f708192a3b4c5d6e7f80912a3b4c5";
    private const string Sha2 = "abcdef0123456789abcdef0123456789abcdef01";

    // ------------------------------------------------------------------ Parser

    [Fact]
    public void ParsesTheZeroSeparatedFormWithEveryAttribute()
    {
        var text = string.Join('\0',
            "worktree /work/repo", "HEAD " + Sha1, "branch refs/heads/main", "",
            "worktree /work/repo.worktrees/feature-x", "HEAD " + Sha2, "branch refs/heads/feature/x", "locked on a USB drive", "",
            "worktree /work/repo.worktrees/gone", "HEAD " + Sha2, "detached", "prunable gitdir file points to non-existent location", "") + "\0";
        var list = GitWorktreeListParser.Parse(text);
        Assert.Equal(3, list.Count);
        Assert.Equal(new GitWorktreeInfo("/work/repo", Sha1, "refs/heads/main"), list[0]);
        Assert.Equal("main", list[0].Branch);
        Assert.Equal("feature/x", list[1].Branch);
        Assert.True(list[1].IsLocked);
        Assert.Equal("on a USB drive", list[1].LockReason);
        Assert.True(list[2].IsDetached);
        Assert.Null(list[2].Branch);
        Assert.True(list[2].IsPrunable);
        Assert.Equal("gitdir file points to non-existent location", list[2].PrunableReason);
    }

    [Fact]
    public void ParsesTheNewlineForm()
    {
        var text = $"worktree /work/repo\nHEAD {Sha1}\nbranch refs/heads/main\n\nworktree /work/other\nHEAD {Sha2}\ndetached\n\n";
        var list = GitWorktreeListParser.Parse(text);
        Assert.Equal(2, list.Count);
        Assert.Equal("main", list[0].Branch);
        Assert.True(list[1].IsDetached);
        Assert.Equal("detached at abcdef0", list[1].BranchText);
    }

    [Fact]
    public void ParsesWindowsLineEndingsInTheNewlineForm()
    {
        var list = GitWorktreeListParser.Parse($"worktree C:/Work/repo\r\nHEAD {Sha1}\r\nbranch refs/heads/main\r\n\r\n");
        Assert.Equal("C:/Work/repo", Assert.Single(list).Path);
        Assert.Equal(Sha1, list[0].Head);
    }

    [Fact]
    public void ParsesTheLastRecordWithoutATrailingBlankLine()
    {
        var list = GitWorktreeListParser.Parse($"worktree /a\nHEAD {Sha1}\nbranch refs/heads/main");
        Assert.Equal("main", Assert.Single(list).Branch);
    }

    [Fact]
    public void ParsesARecordThatFollowsAnotherWithoutABlankLine()
    {
        var list = GitWorktreeListParser.Parse($"worktree /a\nHEAD {Sha1}\nworktree /b\nHEAD {Sha2}\n");
        Assert.Equal(["/a", "/b"], list.Select(w => w.Path));
    }

    [Fact]
    public void ParsesABareMainRepository()
    {
        var list = GitWorktreeListParser.Parse("worktree /srv/repo.git\0bare\0\0worktree /srv/wt\0HEAD " + Sha1 + "\0branch refs/heads/main\0\0");
        Assert.True(list[0].IsBare);
        Assert.Equal("bare", list[0].BranchText);
        Assert.Null(list[0].Head);
    }

    [Fact]
    public void KeepsSpacesAndLettersOutsideAsciiInPaths()
    {
        var list = GitWorktreeListParser.Parse("worktree C:/Users/Zoë Ångström/repo with spaces\0HEAD " + Sha1 + "\0branch refs/heads/ünïcode\0\0");
        Assert.Equal("C:/Users/Zoë Ångström/repo with spaces", list[0].Path);
        Assert.Equal("repo with spaces", list[0].FolderName);
        Assert.Equal("ünïcode", list[0].Branch);
    }

    [Fact]
    public void KeepsANewlineInAPathInTheZeroSeparatedForm()
    {
        var list = GitWorktreeListParser.Parse("worktree /work/odd\nname\0HEAD " + Sha1 + "\0detached\0\0");
        Assert.Equal("/work/odd\nname", Assert.Single(list).Path);
    }

    [Fact]
    public void ReadsLockedWithoutAReason()
    {
        var info = Assert.Single(GitWorktreeListParser.Parse($"worktree /a\nHEAD {Sha1}\ndetached\nlocked\n\n"));
        Assert.True(info.IsLocked);
        Assert.Null(info.LockReason);
    }

    [Fact]
    public void ReadsPrunableWithoutAReason()
    {
        var info = Assert.Single(GitWorktreeListParser.Parse($"worktree /a\0HEAD {Sha1}\0detached\0prunable\0\0"));
        Assert.True(info.IsPrunable);
        Assert.Null(info.PrunableReason);
    }

    [Fact]
    public void UnquotesAQuotedLockReasonInTheNewlineForm()
    {
        var info = Assert.Single(GitWorktreeListParser.Parse($"worktree /a\nHEAD {Sha1}\nbranch refs/heads/x\nlocked \"first line\\nsecond \\\"quoted\\\"\"\n\n"));
        Assert.Equal("first line\nsecond \"quoted\"", info.LockReason);
    }

    [Fact]
    public void KeepsQuotesInAReasonInTheZeroSeparatedForm()
    {
        var info = Assert.Single(GitWorktreeListParser.Parse($"worktree /a\0HEAD {Sha1}\0detached\0locked \"as typed\"\0\0"));
        Assert.Equal("\"as typed\"", info.LockReason);
    }

    [Fact]
    public void SkipsAttributesItDoesNotKnow()
    {
        var info = Assert.Single(GitWorktreeListParser.Parse($"worktree /a\nHEAD {Sha1}\nsomething-new 42\nbranch refs/heads/main\n\n"));
        Assert.Equal("main", info.Branch);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    [InlineData("\0\0")]
    [InlineData("HEAD 1234\nbranch refs/heads/x\n\n")]
    public void ReturnsNothingForEmptyOrHeadlessOutput(string text) => Assert.Empty(GitWorktreeListParser.Parse(text));

    [Fact]
    public void ShowsANewRepositoryWithoutCommits()
    {
        var info = Assert.Single(GitWorktreeListParser.Parse("worktree /a\nHEAD 0000000000000000000000000000000000000000\ndetached\n\n"));
        Assert.Equal("no commits yet", info.BranchText);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("\"tab\\there\"", "tab\there")]
    [InlineData("\"back\\\\slash\"", "back\\slash")]
    [InlineData("\"Zo\\303\\253\"", "Zoë")]
    [InlineData("\"\\342\\202\\254 sign\"", "€ sign")]
    [InlineData("\"\"", "")]
    public void UnquotesCStyle(string quoted, string expected) => Assert.Equal(expected, GitWorktreeListParser.Unquote(quoted));

    [Theory]
    [InlineData("C:/Work/repo/", "repo")]
    [InlineData("/home/me/wt", "wt")]
    [InlineData(@"C:\Work\a b", "a b")]
    public void NamesTheFolder(string path, string expected) => Assert.Equal(expected, new GitWorktreeInfo(path).FolderName);

    [Fact]
    public void CountsChangesFromStatus()
    {
        Assert.Equal(0, GitWorktreeListParser.CountChanges(""));
        Assert.Equal(3, GitWorktreeListParser.CountChanges(" M a.cs\0?? new file.txt\0R  to.cs\0from.cs\0"));
    }

    // ------------------------------------------------------------------ Describe and what each action allows

    [Fact]
    public void DescribesTheMainTheCurrentAndTheMissingWorktree()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Describe");
        var list = new[]
        {
            new GitWorktreeInfo(root.Replace('\\', '/'), Sha1, "refs/heads/main"),
            new GitWorktreeInfo(root + ".worktrees/x", Sha2, "refs/heads/x"),
            new GitWorktreeInfo(root + ".worktrees/gone", Sha2, "refs/heads/gone", IsPrunable: true),
            new GitWorktreeInfo(root + ".worktrees/deleted", Sha2, "refs/heads/deleted"),
        };
        var states = GitWorktreeListParser.Describe(list, root + ".worktrees" + Path.DirectorySeparatorChar + "x" + Path.DirectorySeparatorChar, path => !path.EndsWith("deleted", StringComparison.Ordinal));
        Assert.Equal([true, false, false, false], states.Select(s => s.IsMain));
        Assert.Equal([false, true, false, false], states.Select(s => s.IsCurrent));
        Assert.Equal([false, false, true, true], states.Select(s => s.IsMissing));
    }

    [Fact]
    public void NeitherTheMainNorTheCurrentWorktreeCanBeRemoved()
    {
        var info = new GitWorktreeInfo("/a", Sha1, "refs/heads/main");
        Assert.Contains("main worktree", new GitWorktreeState(info, true, false, false).RemoveProblem);
        Assert.Contains("This window", new GitWorktreeState(info, false, true, false).RemoveProblem);
        Assert.Null(new GitWorktreeState(info, false, false, false).RemoveProblem);
    }

    [Fact]
    public void ALockedOrMissingWorktreeIsNotRemoved()
    {
        Assert.Contains("Unlock it first", new GitWorktreeState(new("/a", Sha1, IsLocked: true), false, false, false).RemoveProblem);
        Assert.Contains("Prune missing", new GitWorktreeState(new("/a", Sha1), false, false, true).RemoveProblem);
    }

    [Fact]
    public void TheCurrentWorktreeIsNotOpenedHereAgain()
    {
        var state = new GitWorktreeState(new("/a", Sha1, "refs/heads/x"), false, true, false);
        Assert.Contains("already", state.OpenHereProblem);
        Assert.Null(state.NewWindowProblem);
    }

    [Fact]
    public void AMissingOrBareWorktreeIsNotOpened()
    {
        Assert.Contains("missing", new GitWorktreeState(new("/a", Sha1), false, false, true).NewWindowProblem);
        Assert.Contains("bare", new GitWorktreeState(new("/a", IsBare: true), true, false, false).OpenHereProblem);
    }

    [Fact]
    public void LockAndUnlockApplyOnlyWhereGitAllowsThem()
    {
        var plain = new GitWorktreeState(new("/a", Sha1, "refs/heads/x"), false, false, false);
        var locked = plain with { Info = plain.Info with { IsLocked = true, LockReason = "on a stick" } };
        Assert.Null(plain.LockProblem);
        Assert.NotNull(plain.UnlockProblem);
        Assert.NotNull(locked.LockProblem);
        Assert.Null(locked.UnlockProblem);
        Assert.Equal("Locked: on a stick", locked.LockText);
        Assert.NotNull((plain with { IsMain = true }).LockProblem);
    }

    // ------------------------------------------------------------------ Folder suggestion

    [Theory]
    [InlineData("feature/login", "feature-login")]
    [InlineData("fix:a*b?c", "fix-a-b-c")]
    [InlineData("a<b>c|d\"e", "a-b-c-d-e")]
    [InlineData(@"back\slash", "back-slash")]
    [InlineData("ünïcode/naïve", "ünïcode-naïve")]
    [InlineData("release.", "release-")]
    [InlineData("con", "con-")]
    [InlineData("LPT1.x", "LPT1-.x")]
    [InlineData("com3.tar.gz", "com3-.tar.gz")]
    [InlineData("LPT\u00B9", "LPT\u00B9-")]
    [InlineData("aux/x", "aux-x")]
    [InlineData("feature/nul", "feature-nul")]
    [InlineData("", "worktree")]
    [InlineData("  ", "worktree")]
    [InlineData("tab\there", "tab-here")]
    public void TurnsABranchIntoOneFolderName(string branch, string expected) => Assert.Equal(expected, GitWorktreePlan.FolderName(branch));

    [Theory]
    [InlineData("LPT1.x")]
    [InlineData("con")]
    [InlineData("Nul.txt")]
    [InlineData("COM\u00B2.data")]
    [InlineData("aux.release.1")]
    public void NoSuggestedFolderIsAReservedDeviceName(string branch)
    {
        var folder = GitWorktreePlan.FolderName(branch);
        Assert.False(GitWorktreePlan.IsReservedName(folder), folder);
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Reserved-" + Guid.NewGuid().ToString("N"), "repo");
        Assert.Null(GitWorktreePlan.FolderProblem(GitWorktreePlan.SuggestFolder(root, branch), root, []));
    }

    [Theory]
    [InlineData("LPT1.x-", true)]
    [InlineData("con", true)]
    [InlineData("CON .txt", true)]
    [InlineData("COM\u00B3", true)]
    [InlineData("LPT1-.x", false)]
    [InlineData("console", false)]
    [InlineData("com10", false)]
    public void KnowsTheNamesWindowsKeepsForDevices(string name, bool reserved) => Assert.Equal(reserved, GitWorktreePlan.IsReservedName(name));

    [Theory]
    [InlineData("LPT1.x-")]
    [InlineData("nul")]
    [InlineData("aux.d/inner")]
    public void AFolderWithAReservedNameInAnySegmentIsRefused(string relative)
    {
        var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Reserved-" + Guid.NewGuid().ToString("N"));
        var problem = GitWorktreePlan.FolderProblem(Path.Combine(container, relative.Replace('/', Path.DirectorySeparatorChar)), Path.Combine(container, "repo"), []);
        Assert.Contains("for a device", problem);
    }

    [Theory]
    [InlineData("ends.")]
    [InlineData("mid./inner")]
    [InlineData("mid /inner")]
    public void AFolderSegmentEndingInADotOrASpaceIsRefused(string relative)
    {
        var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Ends-" + Guid.NewGuid().ToString("N"));
        var problem = GitWorktreePlan.FolderProblem(Path.Combine(container, relative.Replace('/', Path.DirectorySeparatorChar)), Path.Combine(container, "repo"), []);
        Assert.Contains("dot or a space", problem);
    }

    [Fact]
    public void SuggestsAFolderBesideTheRepository()
    {
        var parent = Path.Combine(Path.GetTempPath(), "WpfStudio-Suggest", "Source code");
        var suggestion = GitWorktreePlan.SuggestFolder(Path.Combine(parent, "My Repo") + Path.DirectorySeparatorChar, "feature/login");
        Assert.Equal(Path.Combine(parent, "My Repo.worktrees", "feature-login"), suggestion);
    }

    [Fact]
    public void SuggestsAFolderForAPathWrittenWithForwardSlashes()
    {
        var parent = Path.Combine(Path.GetTempPath(), "WpfStudio-Suggest");
        var suggestion = GitWorktreePlan.SuggestFolder((parent + "/repo").Replace('\\', '/'), "x");
        Assert.Equal(Path.Combine(parent, "repo.worktrees", "x"), suggestion);
    }

    [Fact]
    public void TheSuggestedFolderPassesTheFolderCheck()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Suggest-" + Guid.NewGuid().ToString("N"), "repo");
        Assert.Null(GitWorktreePlan.FolderProblem(GitWorktreePlan.SuggestFolder(root, "feature/a"), root, []));
    }

    // ------------------------------------------------------------------ Folder checks

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AFolderIsRequired(string? folder) => Assert.Contains("Choose a folder", GitWorktreePlan.FolderProblem(folder, Path.GetTempPath(), []));

    [Fact]
    public void ARelativeFolderIsRefused() => Assert.Contains("full path", GitWorktreePlan.FolderProblem("relative/wt", Path.GetTempPath(), []));

    [Fact]
    public void AFolderInsideTheRepositoryIsRefused()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Inside", "repo");
        Assert.Contains("inside the repository", GitWorktreePlan.FolderProblem(Path.Combine(root, "sub", "wt"), root, []));
        Assert.Contains("inside the repository", GitWorktreePlan.FolderProblem(root, root, []));
    }

    [Fact]
    public void AFolderThatHoldsTheRepositoryIsRefused()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Outer", "repo");
        Assert.Contains("repository is inside", GitWorktreePlan.FolderProblem(Path.GetDirectoryName(root), root, []));
    }

    [Fact]
    public void AFolderWhoseNameOnlyStartsLikeTheRepositoryIsAccepted()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Prefix-" + Guid.NewGuid().ToString("N"), "repo");
        Assert.Null(GitWorktreePlan.FolderProblem(root + "-copy", root, []));
    }

    [Theory]
    [InlineData("a|b")]
    [InlineData("what?")]
    [InlineData("star*")]
    [InlineData("ends.")]
    public void AFolderNameWindowsCannotHoldIsRefused(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Names", "repo");
        Assert.NotNull(GitWorktreePlan.FolderProblem(Path.Combine(Path.GetTempPath(), "WpfStudio-Names", name), root, []));
    }

    [Fact]
    public void AnExistingNonEmptyFolderIsRefusedAndAnEmptyOneAccepted()
    {
        var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Existing-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(container, "repo");
        var target = Path.Combine(container, "target folder");
        Directory.CreateDirectory(target);
        try
        {
            Assert.Null(GitWorktreePlan.FolderProblem(target, root, []));
            File.WriteAllText(Path.Combine(target, "note.txt"), "x");
            Assert.Contains("not empty", GitWorktreePlan.FolderProblem(target, root, []));
            Assert.Contains("A file has this name", GitWorktreePlan.FolderProblem(Path.Combine(target, "note.txt"), root, []));
        }
        finally
        {
            Directory.Delete(container, recursive: true);
        }
    }

    [Fact]
    public void AFolderThatIsAlreadyAWorktreeIsRefused()
    {
        var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Known-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(container, "repo");
        var known = Path.Combine(container, "wt");
        Assert.Contains("already at this folder", GitWorktreePlan.FolderProblem(known, root, [new(known.Replace('\\', '/'), Sha1, "refs/heads/x")]));
        Assert.Contains("Prune", GitWorktreePlan.FolderProblem(known, root, [new(known, Sha1, "refs/heads/x", IsPrunable: true)]));
    }

    // ------------------------------------------------------------------ Branch choices and checks

    private static GitRefInfo Local(string name, bool head = false) => new("refs/heads/" + name, GitRefKind.Local, Sha1, null, "", "2026-01-01T00:00:00+00:00", "s", head);
    private static GitRefInfo Remote(string name) => new("refs/remotes/" + name, GitRefKind.Remote, Sha1, null, "", "2026-01-01T00:00:00+00:00", "s", false);
    private static GitRefInfo Tag(string name) => new("refs/tags/" + name, GitRefKind.Tag, Sha1, null, "", "2026-01-01T00:00:00+00:00", "s", false);

    private static readonly GitRefInfo[] Refs = [Local("main", true), Local("feature/b"), Local("Alpha"), Remote("origin/main"), Remote("origin/feature/remote-only"), Remote("origin/feature/b"), Tag("v1")];
    private static readonly GitWorktreeInfo[] Worktrees = [new("/repo", Sha1, "refs/heads/main"), new("/repo.worktrees/b", Sha1, "refs/heads/feature/b")];

    [Fact]
    public void OffersFreeLocalBranchesThenRemoteBranchesWithoutALocalOneThenNew()
    {
        var choices = GitWorktreePlan.BranchChoices(Refs, Worktrees);
        Assert.Equal(["Alpha", "origin/feature/remote-only", ""], choices.Select(c => c.Name));
        Assert.Equal([GitWorktreeBranchKind.Local, GitWorktreeBranchKind.Remote, GitWorktreeBranchKind.New], choices.Select(c => c.Kind));
        Assert.Equal("feature/remote-only", choices[1].LocalName);
        Assert.Equal("New branch…", choices[2].Display);
    }

    [Fact]
    public void OffersOnlyNewBranchWhenNothingElseIsFree() =>
        Assert.Equal([GitWorktreeBranchChoice.NewBranch], GitWorktreePlan.BranchChoices([Local("main", true)], [new("/repo", Sha1, "refs/heads/main")]));

    [Fact]
    public void StartPointsListLocalThenRemoteBranchesButNoTags() =>
        Assert.Equal(["Alpha", "feature/b", "main", "origin/feature/b", "origin/feature/remote-only", "origin/main"], GitWorktreePlan.StartPoints(Refs));

    [Fact]
    public void ABranchCheckedOutElsewhereIsRefusedNamingTheWorktree()
    {
        var problem = GitWorktreePlan.BranchProblem(new(GitWorktreeBranchKind.Local, "feature/b"), null, null, Refs, Worktrees);
        Assert.Contains("/repo.worktrees/b", problem);
        Assert.Contains("already checked out", problem);
    }

    [Fact]
    public void AFreeLocalBranchIsAccepted() => Assert.Null(GitWorktreePlan.BranchProblem(new(GitWorktreeBranchKind.Local, "Alpha"), null, null, Refs, Worktrees));

    [Fact]
    public void ALocalBranchThatWasDeletedMeanwhileIsRefused() =>
        Assert.Contains("no local branch", GitWorktreePlan.BranchProblem(new(GitWorktreeBranchKind.Local, "gone"), null, null, Refs, Worktrees));

    [Fact]
    public void ARemoteBranchIsAcceptedWhenItsLocalNameIsFree() =>
        Assert.Null(GitWorktreePlan.BranchProblem(new(GitWorktreeBranchKind.Remote, "origin/feature/remote-only"), null, null, Refs, Worktrees));

    [Fact]
    public void ARemoteBranchWithALocalBranchOfItsNameIsRefused() =>
        Assert.Contains("already exists", GitWorktreePlan.BranchProblem(new(GitWorktreeBranchKind.Remote, "origin/feature/b"), null, null, Refs, Worktrees));

    [Fact]
    public void ANoChoiceIsRefused() => Assert.Equal("Choose a branch.", GitWorktreePlan.BranchProblem(null, null, null, Refs, Worktrees));

    [Theory]
    [InlineData("", "Enter a branch name.")]
    [InlineData("has space", "cannot contain spaces")]
    [InlineData("-dash", "hyphen")]
    [InlineData("a..b", "\"..\"")]
    [InlineData("x.lock", ".lock")]
    [InlineData("main", "already exists")]
    [InlineData("MAIN", "already exists")]
    public void ANewBranchNameIsCheckedWithTheBranchesTabRules(string name, string expected)
    {
        var problem = GitWorktreePlan.BranchProblem(GitWorktreeBranchChoice.NewBranch, name, "main", Refs, Worktrees);
        Assert.Contains(expected, problem);
        Assert.Equal(GitRefNameRules.Problem(name, Refs.Where(r => r.IsLocal).Select(r => r.Name)), problem);
    }

    [Fact]
    public void ANewBranchNeedsAStartPoint()
    {
        Assert.Contains("starts from", GitWorktreePlan.BranchProblem(GitWorktreeBranchChoice.NewBranch, "topic", null, Refs, Worktrees));
        Assert.Null(GitWorktreePlan.BranchProblem(GitWorktreeBranchChoice.NewBranch, " topic ", "main", Refs, Worktrees));
    }

    // ------------------------------------------------------------------ Arguments

    [Fact]
    public void ListArgumentsAskForTheZeroSeparatedFormFirst()
    {
        Assert.Equal(["worktree", "list", "--porcelain", "-z"], GitWorktreeArguments.List());
        Assert.Equal(["worktree", "list", "--porcelain"], GitWorktreeArguments.List(nul: false));
    }

    [Fact]
    public void AddArgumentsKeepAPathWithSpacesAsOneArgumentAfterTheSeparator()
    {
        Assert.Equal(["worktree", "add", "--", "C:/a b/-wt", "feature/x"], GitWorktreePlan.AddArguments(new(GitWorktreeBranchKind.Local, "feature/x"), "C:/a b/-wt", null, null));
        Assert.Equal(["worktree", "add", "--track", "-b", "feature/x", "--", "C:/a b", "origin/feature/x"], GitWorktreePlan.AddArguments(new(GitWorktreeBranchKind.Remote, "origin/feature/x"), "C:/a b", null, null));
        Assert.Equal(["worktree", "add", "-b", "topic", "--", "C:/a b", "main"], GitWorktreePlan.AddArguments(GitWorktreeBranchChoice.NewBranch, "C:/a b", " topic ", "main"));
    }

    [Fact]
    public void RemoveArgumentsForceOnlyWhenAsked()
    {
        Assert.Equal(["worktree", "remove", "--", "/w"], GitWorktreeArguments.Remove("/w", force: false));
        Assert.Equal(["worktree", "remove", "--force", "--", "/w"], GitWorktreeArguments.Remove("/w", force: true));
    }

    [Fact]
    public void LockArgumentsCarryTheReasonOnlyWhenThereIsOne()
    {
        Assert.Equal(["worktree", "lock", "--reason", "on a stick", "--", "/w"], GitWorktreeArguments.Lock("/w", " on a stick "));
        Assert.Equal(["worktree", "lock", "--", "/w"], GitWorktreeArguments.Lock("/w", "  "));
        Assert.Equal(["worktree", "unlock", "--", "/w"], GitWorktreeArguments.Unlock("/w"));
    }

    [Fact]
    public void PruneArgumentsDryRunFirst()
    {
        Assert.Equal(["worktree", "prune", "--dry-run", "--verbose"], GitWorktreeArguments.Prune(dryRun: true));
        Assert.Equal(["worktree", "prune", "--verbose"], GitWorktreeArguments.Prune(dryRun: false));
    }

    // ------------------------------------------------------------------ Paths

    [Fact]
    public void NormalizesSeparatorsAndTrailingSlashes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-Paths", "a b");
        Assert.Equal(folder, GitWorktreePaths.Normalize(folder + Path.DirectorySeparatorChar));
        Assert.Equal(folder, GitWorktreePaths.Normalize(Path.DirectorySeparatorChar == '\\' ? folder.Replace('\\', '/') : folder));
        Assert.Equal("", GitWorktreePaths.Normalize(" "));
    }

    [Fact]
    public void KeepsAFileSystemRoot()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        Assert.Equal(root, GitWorktreePaths.Normalize(root));
    }

    [Fact]
    public void ComparesPathsWrittenEitherWay()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-Paths", "wt");
        Assert.True(GitWorktreePaths.Same(folder.Replace('\\', '/') + "/", folder));
        Assert.False(GitWorktreePaths.Same(folder + "2", folder));
    }

    [Fact]
    public void ComparesCaseAsTheFileSystemDoes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-Paths", "Case");
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), GitWorktreePaths.Same(folder, folder.ToUpperInvariant()));
    }

    [Fact]
    public void TellsInsideFromBeside()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Paths", "repo");
        Assert.True(GitWorktreePaths.IsInside(Path.Combine(root, "a", "b"), root));
        Assert.True(GitWorktreePaths.IsInside(root, root));
        Assert.False(GitWorktreePaths.IsInside(root + ".worktrees", root));
        Assert.False(GitWorktreePaths.IsInside("", root));
    }

    // ------------------------------------------------------------------ What to open

    [Fact]
    public void OpensTheSameSolutionInAnotherWorktreeElseTheOneAtItsTop()
    {
        var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Open-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(container, "repo");
        var other = Path.Combine(container, "other wt");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        Directory.CreateDirectory(Path.Combine(other, "src"));
        try
        {
            File.WriteAllText(Path.Combine(root, "src", "App.sln"), "");
            File.WriteAllText(Path.Combine(other, "Top.csproj"), "");
            File.WriteAllText(Path.Combine(other, "Top.slnx"), "");
            Assert.Equal(Path.Combine(other, "Top.slnx"), GitWorktreePlan.WorkspaceIn(other, Path.Combine(root, "src", "App.sln"), root));
            File.WriteAllText(Path.Combine(other, "src", "App.sln"), "");
            Assert.Equal(Path.Combine(other, "src", "App.sln"), GitWorktreePlan.WorkspaceIn(other, Path.Combine(root, "src", "App.sln"), root));
            Assert.Equal(Path.Combine(other, "Top.slnx"), GitWorktreePlan.WorkspaceIn(other, null, null));
            Assert.EndsWith("App.sln", GitWorktreePlan.WorkspaceIn(Path.Combine(root, "src"), null, null));
            Assert.Null(GitWorktreePlan.WorkspaceIn(Path.Combine(container, "missing"), null, null));
        }
        finally
        {
            Directory.Delete(container, recursive: true);
        }
    }
}
