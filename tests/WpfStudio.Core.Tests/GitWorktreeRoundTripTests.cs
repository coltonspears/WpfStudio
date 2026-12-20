using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

/// <summary>
/// The worktree argument lists and the parser against a real Git in a temporary folder. Paths Git prints are never compared with
/// paths built here as strings (Git writes forward slashes, and a Windows temp folder may be in its short 8.3 form): worktrees are
/// told apart by their folder names and by what is in them.
/// </summary>
public sealed class GitWorktreeRoundTripTests
{
    [Fact]
    public void AddsAWorktreeForAnExistingLocalBranchAndListsIt()
    {
        using var repo = Repo.Create();
        repo.Run("branch", "feature/login");
        var folder = GitWorktreePlan.SuggestFolder(repo.Root, "feature/login");
        Assert.Null(GitWorktreePlan.FolderProblem(folder, repo.Root, repo.List()));
        repo.Run(GitWorktreePlan.AddArguments(new(GitWorktreeBranchKind.Local, "feature/login"), folder, null, null));

        Assert.Equal("committed\n", File.ReadAllText(Path.Combine(folder, "file.txt")));
        var list = repo.List();
        Assert.Equal(2, list.Count);
        Assert.Equal("trunk", list[0].Branch);
        var added = Assert.Single(list, w => w.FolderName == "feature-login");
        Assert.Equal("feature/login", added.Branch);
        Assert.Equal(repo.Head(), added.Head);
        Assert.Equal("repo ä b.worktrees", Path.GetFileName(Path.GetDirectoryName(added.Path.Replace('/', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public void AddsAWorktreeForARemoteBranchCreatingTheTrackingBranch()
    {
        using var repo = Repo.Create();
        repo.Run("remote", "add", "origin", Path.Combine(repo.Container, "nowhere.git"));
        repo.Run("update-ref", "refs/remotes/origin/feature/remote-only", "HEAD");
        var refs = repo.Refs();
        var choice = Assert.Single(GitWorktreePlan.BranchChoices(refs, repo.List()), c => c.Kind == GitWorktreeBranchKind.Remote);
        Assert.Equal("origin/feature/remote-only", choice.Name);
        Assert.Null(GitWorktreePlan.BranchProblem(choice, null, null, refs, repo.List()));
        var folder = Path.Combine(repo.Container, "remote wt");
        repo.Run(GitWorktreePlan.AddArguments(choice, folder, null, null));

        Assert.Equal("origin/feature/remote-only", repo.Run("rev-parse", "--abbrev-ref", "feature/remote-only@{upstream}").Trim());
        Assert.Equal("feature/remote-only", Assert.Single(repo.List(), w => w.FolderName == "remote wt").Branch);
        Assert.True(File.Exists(Path.Combine(folder, "file.txt")));
    }

    [Fact]
    public void AddsAWorktreeOnANewBranchFromAStartPoint()
    {
        using var repo = Repo.Create();
        var start = repo.Head();
        repo.Write("second.txt", "second\n");
        repo.Commit("Second");
        var folder = Path.Combine(repo.Container, "new ünï branch");
        Assert.Null(GitWorktreePlan.BranchProblem(GitWorktreeBranchChoice.NewBranch, "topic/new", start, repo.Refs(), repo.List()));
        repo.Run(GitWorktreePlan.AddArguments(GitWorktreeBranchChoice.NewBranch, folder, "topic/new", start));

        var added = Assert.Single(repo.List(), w => w.FolderName == "new ünï branch");
        Assert.Equal("topic/new", added.Branch);
        Assert.Equal(start, added.Head);
        Assert.False(File.Exists(Path.Combine(folder, "second.txt")));
        Assert.Contains(repo.Refs(), r => r.IsLocal && r.Name == "topic/new");
    }

    [Fact]
    public void AnExistingEmptyFolderTakesAWorktree()
    {
        using var repo = Repo.Create();
        var folder = Path.Combine(repo.Container, "empty");
        Directory.CreateDirectory(folder);
        Assert.Null(GitWorktreePlan.FolderProblem(folder, repo.Root, repo.List()));
        repo.Run(GitWorktreePlan.AddArguments(GitWorktreeBranchChoice.NewBranch, folder, "in-empty", "trunk"));
        Assert.True(File.Exists(Path.Combine(folder, "file.txt")));
    }

    [Fact]
    public void ABranchCheckedOutInAnotherWorktreeIsRefusedByTheCheckAsByGit()
    {
        using var repo = Repo.Create();
        repo.Run("branch", "busy");
        repo.Run(GitWorktreeArguments.AddLocal(Path.Combine(repo.Container, "first"), "busy"));
        var list = repo.List();
        Assert.DoesNotContain(GitWorktreePlan.BranchChoices(repo.Refs(), list), c => c.Name == "busy");
        var problem = GitWorktreePlan.BranchProblem(new(GitWorktreeBranchKind.Local, "busy"), null, null, repo.Refs(), list);
        Assert.Contains("already checked out", problem);
        Assert.Contains("first", problem);
        Assert.NotEqual(0, repo.TryRun(GitWorktreeArguments.AddLocal(Path.Combine(repo.Container, "second"), "busy")).ExitCode);
        Assert.False(Directory.Exists(Path.Combine(repo.Container, "second")));
    }

    [Fact]
    public void ListsTheSameInBothForms()
    {
        using var repo = Repo.Create();
        repo.Run(GitWorktreeArguments.AddNew(Path.Combine(repo.Container, "both forms"), "both", "trunk"));
        repo.Run(GitWorktreeArguments.Lock(Path.Combine(repo.Container, "both forms"), "kept on a drive: ü \"x\""));
        var zero = GitWorktreeListParser.Parse(repo.Run(GitWorktreeArguments.List(nul: true)));
        var lines = GitWorktreeListParser.Parse(repo.Run(GitWorktreeArguments.List(nul: false)));
        Assert.Equal(zero, lines);
        Assert.Equal("kept on a drive: ü \"x\"", zero[1].LockReason);
    }

    [Fact]
    public void LocksWithAReasonAndUnlocks()
    {
        using var repo = Repo.Create();
        var folder = Path.Combine(repo.Container, "locked wt");
        repo.Run(GitWorktreeArguments.AddNew(folder, "lockme", "trunk"));
        repo.Run(GitWorktreeArguments.Lock(folder, "on a USB drive"));
        var locked = Assert.Single(repo.List(), w => w.FolderName == "locked wt");
        Assert.True(locked.IsLocked);
        Assert.Equal("on a USB drive", locked.LockReason);
        var state = GitWorktreeListParser.Describe(repo.List(), null, Directory.Exists)[1];
        Assert.NotNull(state.RemoveProblem);
        Assert.Null(state.UnlockProblem);

        repo.Run(GitWorktreeArguments.Unlock(folder));
        Assert.False(Assert.Single(repo.List(), w => w.FolderName == "locked wt").IsLocked);
        repo.Run(GitWorktreeArguments.Lock(folder, null));
        var reasonless = Assert.Single(repo.List(), w => w.FolderName == "locked wt");
        Assert.True(reasonless.IsLocked);
        Assert.Null(reasonless.LockReason);
    }

    [Fact]
    public void RemoveIsRefusedWithChangesAndDoneWithForce()
    {
        using var repo = Repo.Create();
        var folder = Path.Combine(repo.Container, "dirty wt");
        repo.Run(GitWorktreeArguments.AddNew(folder, "dirty", "trunk"));
        File.WriteAllText(Path.Combine(folder, "file.txt"), "changed\n");
        File.WriteAllText(Path.Combine(folder, "new file.txt"), "new\n");
        Assert.Equal(2, GitWorktreeListParser.CountChanges(repo.RunIn(folder, GitWorktreeArguments.Status())));

        var refused = repo.TryRun(GitWorktreeArguments.Remove(folder, force: false));
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("--force", refused.Error);
        Assert.True(File.Exists(Path.Combine(folder, "new file.txt")));
        Assert.Equal(2, repo.List().Count);

        repo.Run(GitWorktreeArguments.Remove(folder, force: true));
        Assert.False(Directory.Exists(folder));
        Assert.Single(repo.List());
        Assert.Contains(repo.Refs(), r => r.IsLocal && r.Name == "dirty");
    }

    [Fact]
    public void RemovesACleanWorktreeWithoutForce()
    {
        using var repo = Repo.Create();
        var folder = Path.Combine(repo.Container, "clean wt");
        repo.Run(GitWorktreeArguments.AddNew(folder, "clean", "trunk"));
        Assert.Equal(0, GitWorktreeListParser.CountChanges(repo.RunIn(folder, GitWorktreeArguments.Status())));
        repo.Run(GitWorktreeArguments.Remove(folder, force: false));
        Assert.False(Directory.Exists(folder));
        Assert.Single(repo.List());
    }

    [Fact]
    public void PrunesAWorktreeWhoseFolderWasDeletedAfterADryRun()
    {
        using var repo = Repo.Create();
        var folder = Path.Combine(repo.Container, "deleted wt");
        repo.Run(GitWorktreeArguments.AddNew(folder, "deleted", "trunk"));
        Repo.DeleteFolder(folder);

        var missing = Assert.Single(repo.List(), w => w.FolderName == "deleted wt");
        Assert.True(missing.IsPrunable);
        Assert.True(GitWorktreeListParser.Describe(repo.List(), null, Directory.Exists)[1].IsMissing);
        Assert.Contains("Prune", GitWorktreePlan.FolderProblem(folder, repo.Root, repo.List()));

        var dryRun = repo.TryRun(GitWorktreeArguments.Prune(dryRun: true));
        Assert.Equal(0, dryRun.ExitCode);
        // Git names its record of the worktree after the folder, with characters it does not keep in a name replaced.
        Assert.Contains("worktrees/deleted", dryRun.Output + dryRun.Error);
        Assert.Equal(2, repo.List().Count);

        repo.Run(GitWorktreeArguments.Prune(dryRun: false));
        Assert.Single(repo.List());
        Assert.Null(GitWorktreePlan.FolderProblem(folder, repo.Root, repo.List()));
    }

    [Fact]
    public void DescribesTheWorktreeThisWindowIsIn()
    {
        using var repo = Repo.Create();
        var folder = Path.Combine(repo.Container, "current wt");
        repo.Run(GitWorktreeArguments.AddNew(folder, "current", "trunk"));
        // The window's own root comes from Git, as the Git pane reads it.
        var top = repo.RunIn(folder, ["rev-parse", "--show-toplevel"]).TrimEnd('\r', '\n');
        var states = GitWorktreeListParser.Describe(repo.List(), top, Directory.Exists);
        Assert.Equal([true, false], states.Select(s => s.IsMain));
        Assert.Equal([false, true], states.Select(s => s.IsCurrent));
        Assert.NotNull(states[1].RemoveProblem);
        Assert.NotNull(states[1].OpenHereProblem);
        Assert.Null(states[0].OpenHereProblem);
    }

    private sealed class Repo : IDisposable
    {
        private Repo(string container, string root)
        {
            Container = container;
            Root = root;
        }

        public string Container { get; }
        public string Root { get; }

        public static Repo Create()
        {
            var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Worktrees-" + Guid.NewGuid().ToString("N"));
            var repo = new Repo(container, Path.Combine(container, "repo ä b"));
            Directory.CreateDirectory(repo.Root);
            repo.Run("init", "--quiet");
            repo.Run("config", "user.name", "Worktree tester");
            repo.Run("config", "user.email", "worktrees@example.invalid");
            repo.Run("config", "commit.gpgsign", "false");
            repo.Run("config", "core.autocrlf", "false");
            // Never the default branch name: it differs between Git versions and machines.
            repo.Run("checkout", "--quiet", "-b", "trunk");
            repo.Write("file.txt", "committed\n");
            repo.Commit("First");
            return repo;
        }

        public void Write(string name, string text) => File.WriteAllText(Path.Combine(Root, name), text);

        public void Commit(string message)
        {
            Run("add", "--all");
            Run("commit", "--quiet", "-m", message);
        }

        public string Head() => Run("rev-parse", "HEAD").Trim();
        public IReadOnlyList<GitWorktreeInfo> List() => GitWorktreeListParser.Parse(Run(GitWorktreeArguments.List()));
        public IReadOnlyList<GitRefInfo> Refs() => GitRefList.Parse(Run("for-each-ref", GitRefList.Format, "refs/heads", "refs/remotes", "refs/tags"));
        public string Run(params string[] arguments) => Run((IReadOnlyList<string>)arguments);
        public string Run(IReadOnlyList<string> arguments) => RunIn(Root, arguments);

        public string RunIn(string directory, IReadOnlyList<string> arguments)
        {
            var (code, output, error) = Start(directory, arguments);
            Assert.True(code == 0, $"git {string.Join(' ', arguments)} failed: {error}");
            return output;
        }

        public (int ExitCode, string Output, string Error) TryRun(IReadOnlyList<string> arguments) => Start(Root, arguments);

        /// <summary>As the Git pane runs Git: arguments one by one, paths unquoted, no prompts.</summary>
        private static (int ExitCode, string Output, string Error) Start(string directory, IReadOnlyList<string> arguments)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var argument in new[] { "-c", "core.quotepath=false", "-c", "color.ui=false" }.Concat(arguments)) start.ArgumentList.Add(argument);
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Close();
            process.WaitForExit();
            return (process.ExitCode, output.Result, error.Result);
        }

        /// <summary>Git marks its object files read-only, which Windows will not delete.</summary>
        public static void DeleteFolder(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }

        public void Dispose() => DeleteFolder(Container);
    }
}
