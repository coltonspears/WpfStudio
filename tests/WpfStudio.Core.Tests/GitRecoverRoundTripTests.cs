using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

/// <summary>
/// The Recover lost work service against a real Git in a temporary repository: reading the reflog, marking lost commits, finding a
/// dropped stash, the actions, and Undo ending exactly where the branch was. Each test makes its own repository, so its stash and
/// reflog are its own.
/// </summary>
public sealed class GitRecoverRoundTripTests
{
    private const int Limit = 1000;

    [Fact]
    public async Task ReadsARealReflogWhoseSubjectHoldsTheSeparators()
    {
        using var repo = Repo.Create();
        const string Odd = "Odd: \u0001 @{1} } %x00 tab\there";
        repo.Write("file.txt", "odd\n");
        repo.Commit(Odd);

        var log = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Equal(2, log.Entries.Count);
        var newest = log.Entries[0];
        Assert.Equal((GitRecoverAction.Commit, "commit", "HEAD@{0}"), (newest.Action, newest.Badge, newest.Selector));
        Assert.Equal(Odd, newest.CommitSubject);
        // Git writes the reflog message with its whitespace collapsed; the commit keeps its own.
        Assert.StartsWith("commit: Odd: \u0001 @{1} } %x00", newest.ReflogSubject, StringComparison.Ordinal);
        Assert.Equal(repo.Head(), newest.Id);
        Assert.Equal(1, newest.ParentCount);
        Assert.Equal((GitRecoverAction.Commit, "First", 0), (log.Entries[1].Action, log.Entries[1].CommitSubject, log.Entries[1].ParentCount));
        Assert.All(log.Entries, entry => Assert.False(entry.IsLost));
        Assert.True(log.Entries[0].When >= log.Entries[1].When);
        Assert.Equal(("trunk", repo.Head(), true), (log.CurrentBranch, log.Head, log.IsClean));
        Assert.Null(log.Undo);
        Assert.False(log.HasMore);

        var limited = await repo.Service.LoadAsync(repo.Root, null, 1, CancellationToken.None);
        Assert.True(limited.HasMore);
        Assert.Single(limited.Entries);
    }

    [Fact]
    public async Task MarksTheCommitsAHardResetLeftAsLostAndUndoesIt()
    {
        using var repo = Repo.Create();
        repo.Write("file.txt", "second\n");
        repo.Commit("Second");
        var second = repo.Head();
        repo.Write("file.txt", "third\n");
        repo.Commit("Third");
        var third = repo.Head();
        repo.Run("reset", "--hard", "--quiet", "HEAD~2");
        var first = repo.Head();

        var log = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Equal(GitRecoverAction.Reset, log.Entries[0].Action);
        Assert.Equal("moving to HEAD~2", log.Entries[0].Summary);
        Assert.Equal([third, second], log.Entries.Where(entry => entry.IsLost).Select(entry => entry.Id).Distinct());
        Assert.False(log.Entries.Single(entry => entry.Id == first && entry.Action == GitRecoverAction.Reset).IsLost);
        Assert.Null(log.LostProblem);

        var undo = log.Undo;
        Assert.NotNull(undo);
        Assert.Equal((GitRecoverAction.Reset, "trunk", first, third, "Third"), (undo.Action, undo.Branch, undo.From, undo.To, undo.ToSubject));
        Assert.Equal("Undo reset", undo.Label);

        // A change of its own in a file the reset did not touch stays.
        repo.Write("notes.txt", "mine\n");
        Assert.Equal("trunk is back at " + third[..7] + ", where it was before the reset.", await repo.Service.UndoAsync(repo.Root, undo, CancellationToken.None));
        Assert.Equal(third, repo.Head());
        Assert.Equal("third\n", repo.Read("file.txt"));
        Assert.Equal("mine\n", repo.Read("notes.txt"));
        Assert.Equal("?? notes.txt\n", repo.Run("status", "--porcelain"));
        var after = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.DoesNotContain(after.Entries, entry => entry.Id == third && entry.IsLost);
        // The undo was itself a reset, so it can be undone too.
        Assert.Equal(first, after.Undo?.To);
    }

    [Fact]
    public async Task MarksTheCommitAnAmendReplacedAsLostAndUndoesItWithTheChangesStaged()
    {
        using var repo = Repo.Create();
        repo.Write("file.txt", "good\n");
        repo.Commit("Good");
        var good = repo.Head();
        repo.Write("file.txt", "better\n");
        repo.Write("added.txt", "added\n");
        repo.Run("add", "--all");
        repo.Run("commit", "--quiet", "--amend", "-m", "Better");
        var amended = repo.Head();

        var log = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Equal((GitRecoverAction.Amend, "amend", "Better"), (log.Entries[0].Action, log.Entries[0].Badge, log.Entries[0].Summary));
        Assert.True(log.Entries.Single(entry => entry.Id == good).IsLost);
        Assert.False(log.Entries[0].IsLost);
        var undo = Assert.IsType<GitRecoverUndo>(log.Undo);
        Assert.Equal((amended, good), (undo.From, undo.To));

        await repo.Service.UndoAsync(repo.Root, undo, CancellationToken.None);
        Assert.Equal(good, repo.Head());
        Assert.Equal("better\n", repo.Read("file.txt"));
        // Back to the moment before the amend: its changes staged, nothing else.
        Assert.Equal("A  added.txt\nM  file.txt\n", repo.Run("status", "--porcelain"));
    }

    [Fact]
    public async Task MarksTheCommitsOfADeletedBranchAsLost()
    {
        using var repo = Repo.Create();
        repo.Run("checkout", "--quiet", "-b", "topic");
        repo.Write("topic.txt", "topic\n");
        repo.Commit("Topic work");
        var topic = repo.Head();
        repo.Run("checkout", "--quiet", "trunk");
        repo.Run("branch", "-D", "topic");

        var log = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Equal(GitRecoverAction.Checkout, log.Entries[0].Action);
        Assert.Equal("moving from topic to trunk", log.Entries[0].Summary);
        Assert.True(log.Entries.Single(entry => entry.Id == topic).IsLost);
        Assert.Equal(["trunk"], log.Branches);
        Assert.Null(log.Undo);

        // A tag or a remote branch keeps a commit just as a branch does.
        repo.Run("tag", "kept", topic);
        Assert.DoesNotContain((await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None)).Entries, entry => entry.IsLost);
        repo.Run("tag", "-d", "kept");
        repo.Run("update-ref", "refs/remotes/origin/topic", topic);
        Assert.DoesNotContain((await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None)).Entries, entry => entry.IsLost);

        // A branch's own reflog lists only what moved that branch.
        var trunk = await repo.Service.LoadAsync(repo.Root, "trunk", Limit, CancellationToken.None);
        Assert.Equal("trunk@{0}", Assert.Single(trunk.Entries).Selector);
        Assert.Equal("trunk", trunk.Branch);
    }

    [Fact]
    public async Task CreatesABranchAtALostCommitAfterCheckingTheName()
    {
        using var repo = Repo.Create();
        repo.Write("file.txt", "lost\n");
        repo.Commit("Lost");
        var lost = repo.Head();
        repo.Run("reset", "--hard", "--quiet", "HEAD~1");
        repo.Run("branch", "feature/x");

        Assert.Contains("already exists", await repo.Service.BranchNameProblemAsync(repo.Root, "trunk", CancellationToken.None));
        Assert.Contains("space", await repo.Service.BranchNameProblemAsync(repo.Root, "two words", CancellationToken.None));
        Assert.Contains("feature/x", await repo.Service.BranchNameProblemAsync(repo.Root, "feature", CancellationToken.None));
        Assert.Contains("feature/x", await repo.Service.BranchNameProblemAsync(repo.Root, "feature/x/y", CancellationToken.None));
        Assert.Contains(".lock", await repo.Service.BranchNameProblemAsync(repo.Root, "a.lock", CancellationToken.None));
        Assert.Null(await repo.Service.BranchNameProblemAsync(repo.Root, "rescue/lost-ä", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.CreateBranchAsync(repo.Root, "trunk", lost, CancellationToken.None));

        Assert.Equal($"Created the branch rescue/lost-ä at {lost[..7]}.", await repo.Service.CreateBranchAsync(repo.Root, " rescue/lost-ä ", lost, CancellationToken.None));
        Assert.Equal(lost, repo.Run("rev-parse", "refs/heads/rescue/lost-ä").Trim());
        Assert.Equal("trunk", repo.Run("symbolic-ref", "--short", "HEAD").Trim());
        Assert.DoesNotContain((await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None)).Entries, entry => entry.IsLost);
    }

    [Fact]
    public async Task FindsADroppedStashAndAppliesIt()
    {
        using var repo = Repo.Create();
        repo.Write("file.txt", "stashed change\n");
        repo.Write("untracked.txt", "untracked\n");
        repo.Run("stash", "push", "--quiet", "--include-untracked", "-m", "keep this");
        repo.Run("stash", "drop", "--quiet");
        repo.Write("file.txt", "still stashed\n");
        repo.Run("stash", "push", "--quiet", "-m", "still listed");
        Assert.Equal("committed\n", repo.Read("file.txt"));
        Assert.False(File.Exists(Path.Combine(repo.Root, "untracked.txt")));

        var dropped = Assert.Single(await repo.Service.FindDroppedStashesAsync(repo.Root, CancellationToken.None));
        Assert.Equal(("keep this", "trunk", true), (dropped.Message, dropped.Branch, dropped.HasUntrackedFiles));

        await repo.Service.ApplyStashAsync(repo.Root, dropped.Id, CancellationToken.None);
        Assert.Equal("stashed change\n", repo.Read("file.txt"));
        Assert.Equal("untracked\n", repo.Read("untracked.txt"));
        // The stash that is still listed stays where it was.
        Assert.Contains("still listed", repo.Run("stash", "list"));

        // A commit that is not a stash is refused, whatever fsck thinks of it.
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.ApplyStashAsync(repo.Root, repo.Head(), CancellationToken.None));
    }

    [Fact]
    public async Task UndoesAFinishedRebase()
    {
        using var repo = Repo.Create();
        var (topicTip, trunkTip) = PrepareRebase(repo);
        repo.Run("checkout", "--quiet", "topic");
        repo.Run("rebase", "--quiet", "trunk");
        Assert.NotEqual(topicTip, repo.Head());

        var log = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Equal((GitRecoverAction.RebaseFinish, "rebase done"), (log.Entries[0].Action, log.Entries[0].Badge));
        Assert.Contains(log.Entries, entry => entry.Action == GitRecoverAction.RebaseStart);
        var undo = Assert.IsType<GitRecoverUndo>(log.Undo);
        Assert.Equal(("topic", topicTip, "Undo rebase"), (undo.Branch, undo.To, undo.Label));

        await repo.Service.UndoAsync(repo.Root, undo, CancellationToken.None);
        Assert.Equal(topicTip, repo.Head());
        Assert.Equal("topic", repo.Run("symbolic-ref", "--short", "HEAD").Trim());
        Assert.Equal("", repo.Run("status", "--porcelain"));
        Assert.False(File.Exists(Path.Combine(repo.Root, "trunk.txt")));
        Assert.Equal(trunkTip, repo.Run("rev-parse", "trunk").Trim());
    }

    [Fact]
    public async Task UndoesARebaseStartedFromAnotherBranch()
    {
        using var repo = Repo.Create();
        var (topicTip, _) = PrepareRebase(repo);
        // "git rebase trunk topic" from trunk: the entry before "rebase (start)" is trunk's tip, not where topic was.
        repo.Run("rebase", "--quiet", "trunk", "topic");

        var undo = Assert.IsType<GitRecoverUndo>((await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None)).Undo);
        Assert.Equal(topicTip, undo.To);
        await repo.Service.UndoAsync(repo.Root, undo, CancellationToken.None);
        Assert.Equal(topicTip, repo.Head());
        Assert.Equal("", repo.Run("status", "--porcelain"));
    }

    [Fact]
    public async Task RefusesAnUndoOrResetThatNoLongerMatchesTheRepository()
    {
        using var repo = Repo.Create();
        repo.Write("file.txt", "second\n");
        repo.Commit("Second");
        repo.Run("reset", "--hard", "--quiet", "HEAD~1");
        var undo = Assert.IsType<GitRecoverUndo>((await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None)).Undo);
        repo.Write("file.txt", "third\n");
        repo.Commit("Third");
        var third = repo.Head();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.UndoAsync(repo.Root, undo, CancellationToken.None));
        Assert.Contains("changed since", refused.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.ResetAsync(repo.Root, GitResetMode.Hard, undo.To, undo.From, CancellationToken.None));
        Assert.Equal(third, repo.Head());
        Assert.Equal("third\n", repo.Read("file.txt"));
    }

    [Fact]
    public async Task ResetsCherryPicksAndChecksOutAnEntry()
    {
        using var repo = Repo.Create();
        repo.Write("picked.txt", "picked\n");
        repo.Commit("Picked");
        var picked = repo.Head();
        repo.Run("reset", "--hard", "--quiet", "HEAD~1");
        var first = repo.Head();

        var impact = await repo.Service.GetResetImpactAsync(repo.Root, picked, hard: true, CancellationToken.None);
        Assert.Equal((first, "trunk"), (impact.Head, impact.Branch));
        Assert.Empty(impact.Leaving);
        Assert.Empty(impact.Overwritten);

        // An untracked file where the commit has one is named before a hard reset, and the reset refuses to replace it.
        repo.Write("picked.txt", "mine\n");
        Assert.Equal(["picked.txt"], (await repo.Service.GetResetImpactAsync(repo.Root, picked, hard: true, CancellationToken.None)).Overwritten);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.ResetAsync(repo.Root, GitResetMode.Hard, picked, first, CancellationToken.None));
        Assert.Equal("mine\n", repo.Read("picked.txt"));
        File.Delete(Path.Combine(repo.Root, "picked.txt"));

        await repo.Service.CherryPickAsync(repo.Root, picked, 1, CancellationToken.None);
        Assert.Equal("picked\n", repo.Read("picked.txt"));
        Assert.Equal(first, repo.Run("rev-parse", "HEAD~1").Trim());
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.CherryPickAsync(repo.Root, repo.Head(), 1, CancellationToken.None));

        var leaving = await repo.Service.GetResetImpactAsync(repo.Root, first, hard: false, CancellationToken.None);
        Assert.EndsWith(" Picked", Assert.Single(leaving.Leaving), StringComparison.Ordinal);
        Assert.Equal("trunk now points at " + picked[..7] + ".", await repo.Service.ResetAsync(repo.Root, GitResetMode.Hard, picked, repo.Head(), CancellationToken.None));
        Assert.Equal(picked, repo.Head());

        repo.Write("file.txt", "dirty\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.CheckoutAsync(repo.Root, first, CancellationToken.None));
        repo.Run("checkout", "--quiet", "--", "file.txt");
        await repo.Service.CheckoutAsync(repo.Root, first, CancellationToken.None);
        Assert.Equal(first, repo.Head());
        var detached = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Null(detached.CurrentBranch);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Service.ResetAsync(repo.Root, GitResetMode.Soft, picked, first, CancellationToken.None));
    }

    [Fact]
    public async Task FindsTheRepositoryOrSaysWhyThereIsNone()
    {
        using var repo = Repo.Create();
        var nested = Path.Combine(repo.Root, "src");
        Directory.CreateDirectory(nested);
        var found = await repo.Service.FindRepositoryAsync(Path.Combine(nested, "App.csproj"), CancellationToken.None);
        Assert.Null(found.Message);
        Assert.Equal("repo ä b", Path.GetFileName(found.Root));

        var outside = Path.Combine(repo.Container, "plain");
        Directory.CreateDirectory(outside);
        Assert.NotNull((await new GitRecoverService(new Runner(ceiling: repo.Container)).FindRepositoryAsync(outside, CancellationToken.None)).Message);
        Assert.NotNull((await repo.Service.FindRepositoryAsync(null, CancellationToken.None)).Message);
    }

    [Fact]
    public async Task ARepositoryWithoutCommitsShowsAnEmptyList()
    {
        using var repo = Repo.Create(commit: false);
        var log = await repo.Service.LoadAsync(repo.Root, null, Limit, CancellationToken.None);
        Assert.Empty(log.Entries);
        Assert.Null(log.Head);
        Assert.Null(log.Undo);
        Assert.Empty(await repo.Service.FindDroppedStashesAsync(repo.Root, CancellationToken.None));
    }

    /// <summary>trunk and topic part at First; each gets its own commit. Returns where topic and trunk point.</summary>
    private static (string Topic, string Trunk) PrepareRebase(Repo repo)
    {
        repo.Run("checkout", "--quiet", "-b", "topic");
        repo.Write("topic.txt", "one\n");
        repo.Commit("Topic one");
        repo.Write("topic.txt", "two\n");
        repo.Commit("Topic two");
        var topic = repo.Head();
        repo.Run("checkout", "--quiet", "trunk");
        repo.Write("trunk.txt", "trunk\n");
        repo.Commit("Trunk work");
        return (topic, repo.Head());
    }

    /// <summary>Real Git, run as the application runs it: arguments one by one, paths literal, no prompts, no pager.</summary>
    private sealed class Runner(string? ceiling = null) : IGitRecoverRunner
    {
        public async Task<GitRecoverRun> RunAsync(string directory, IReadOnlyList<string> arguments, GitRecoverRunOptions options, CancellationToken cancellationToken)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false)
            };
            if (options.ReadOnly) start.ArgumentList.Add("--no-optional-locks");
            foreach (var argument in new[] { "--no-pager", options.StashPathspecs ? "--noglob-pathspecs" : "--literal-pathspecs", "-c", "core.quotepath=false", "-c", "color.ui=false" }.Concat(arguments))
                start.ArgumentList.Add(argument);
            Repo.Isolate(start, ceiling);
            if (options.NoEditor) start.Environment["GIT_EDITOR"] = ":";
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            if (options.Input is not null) await process.StandardInput.WriteAsync(options.Input.AsMemory(), cancellationToken);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken);
            return new(process.ExitCode, await output, await error);
        }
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
        public GitRecoverService Service { get; } = new(new Runner());

        public static Repo Create(bool commit = true)
        {
            var container = Path.Combine(Path.GetTempPath(), "WpfStudio-Recover-" + Guid.NewGuid().ToString("N"));
            var repo = new Repo(container, Path.Combine(container, "repo ä b"));
            Directory.CreateDirectory(repo.Root);
            repo.Run("init", "--quiet");
            repo.Run("config", "user.name", "Recover tester");
            repo.Run("config", "user.email", "recover@example.invalid");
            repo.Run("config", "commit.gpgsign", "false");
            repo.Run("config", "core.autocrlf", "false");
            // Never the default branch name: it differs between Git versions and machines.
            repo.Run("checkout", "--quiet", "-b", "trunk");
            if (commit)
            {
                repo.Write("file.txt", "committed\n");
                repo.Commit("First");
            }
            return repo;
        }

        public void Write(string name, string text) => File.WriteAllText(Path.Combine(Root, name), text);
        public string Read(string name) => File.ReadAllText(Path.Combine(Root, name));

        public void Commit(string message)
        {
            Run("add", "--all");
            Run("commit", "--quiet", "-m", message);
        }

        public string Head() => Run("rev-parse", "HEAD").Trim();

        public string Run(params string[] arguments)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var argument in new[] { "-c", "core.quotepath=false", "-c", "color.ui=false" }.Concat(arguments)) start.ArgumentList.Add(argument);
            Isolate(start, null);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Close();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)} failed: {error.Result}");
            return output.Result;
        }

        /// <summary>
        /// Git works on this test's repository and nothing else: variables a hook or a shell may have set that name another
        /// repository are removed, and with <paramref name="ceiling"/> Git does not look above that folder for one.
        /// </summary>
        public static void Isolate(ProcessStartInfo start, string? ceiling)
        {
            foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY", "GIT_COMMON_DIR", "GIT_PREFIX" }) start.Environment.Remove(name);
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            if (ceiling is not null) start.Environment["GIT_CEILING_DIRECTORIES"] = ceiling;
        }

        /// <summary>Git marks its object files read-only, which Windows will not delete.</summary>
        private static void DeleteFolder(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }

        public void Dispose() => DeleteFolder(Container);
    }
}
