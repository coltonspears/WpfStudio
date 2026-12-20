using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Git.RebasePlan;

/// <summary>Where the rebase starts from: a branch (local or remote-tracking) or the last N commits of the current branch.</summary>
/// <param name="Ref">The branch, as Git names it (<c>main</c>, <c>origin/main</c>); null for the last N commits.</param>
public sealed record RebasePlanOnto(string Label, string? Ref)
{
    public bool IsLastCommits => Ref is null;
    public static RebasePlanOnto LastCommits { get; } = new("The last N commits", null);
    public override string ToString() => Label;
}

/// <summary>The repository as the form opens on it.</summary>
/// <param name="Branch">The checked-out branch; null when HEAD is detached.</param>
/// <param name="CommitCount">Commits reachable from HEAD, the most "the last N commits" can take (capped at <see cref="RebasePlanRules.MaxCommits"/>).</param>
/// <param name="InProgress">A rebase Git is in the middle of, possibly started outside the IDE.</param>
/// <param name="BackupId">The commit the branch's backup ref names, from the last rebase run here; null when there is none.</param>
public sealed record RebasePlanRepository(string Root, string? Branch, string? HeadId, string? Upstream, string? DefaultBranch,
    IReadOnlyList<string> LocalBranches, IReadOnlyList<string> RemoteBranches, int CommitCount, bool IsDirty, RebasePlanStop? InProgress, string? BackupId)
{
    /// <summary>The choices for Onto: the upstream, the default branch, every other local then remote branch, then the last N commits.</summary>
    public IReadOnlyList<RebasePlanOnto> OntoChoices
    {
        get
        {
            var choices = new List<RebasePlanOnto>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string? name, string label)
            {
                if (name is not null && name != Branch && seen.Add(name)) choices.Add(new(label, name));
            }
            Add(Upstream, $"{Upstream} (upstream)");
            Add(DefaultBranch, $"{DefaultBranch} (default branch)");
            foreach (var local in LocalBranches) Add(local, local);
            foreach (var remote in RemoteBranches) Add(remote, remote);
            choices.Add(RebasePlanOnto.LastCommits);
            return choices;
        }
    }

    /// <summary>The upstream when there is one, else the default branch unless it is the branch itself, else the last N commits.</summary>
    public RebasePlanOnto DefaultOnto => OntoChoices[0];
}

/// <summary>The commits a plan works on.</summary>
/// <param name="UpstreamId">The commit handed to <c>git rebase -i</c>; null to rebase from the root.</param>
/// <param name="BaseUnchanged">The commits stay on the commit they start from, so an unchanged prefix keeps its identity.</param>
public sealed record RebasePlanRange(string HeadId, string? UpstreamId, bool BaseUnchanged, IReadOnlyList<RebasePlanCommit> Commits, bool IsTruncated);

/// <summary>A plan to run.</summary>
public sealed record RebasePlanRequest(string Root, string Branch, RebasePlanRange Range, IReadOnlyList<RebasePlanStep> Steps, bool Autostash);

/// <summary>How a run ended: finished, or stopped for the user. <see cref="AutostashConflicted"/> says the stashed changes did not apply back cleanly and are still in the stash.</summary>
public sealed record RebasePlanRunResult(RebasePlanStop? Stop, string Output, bool AutostashConflicted = false)
{
    public bool Completed => Stop is null;
}

/// <summary>Reads and runs interactive rebases. The App's form talks to this, so its tests can use a fake.</summary>
public interface IRebasePlanRunner
{
    Task<RebasePlanRepository> ReadRepositoryAsync(string path, CancellationToken cancellationToken = default);
    Task<RebasePlanRange> ReadRangeAsync(string root, RebasePlanOnto onto, int lastCount, CancellationToken cancellationToken = default);
    Task<RebasePlanRunResult> StartAsync(RebasePlanRequest request, CancellationToken cancellationToken = default);
    Task<RebasePlanRunResult> ContinueAsync(string root, CancellationToken cancellationToken = default);
    Task<RebasePlanRunResult> SkipAsync(string root, CancellationToken cancellationToken = default);
    Task AbortAsync(string root, CancellationToken cancellationToken = default);
    /// <summary>Puts <paramref name="branch"/> back on its backup ref and returns the commit it now names.</summary>
    Task<string> UndoAsync(string root, string branch, CancellationToken cancellationToken = default);
    Task<RebasePlanStop?> ReadStopAsync(string root, CancellationToken cancellationToken = default);
}

/// <summary>
/// Runs a plan with <c>git rebase -i</c> and never opens an editor. The todo is written to a temporary file and Git's sequence
/// editor is <c>cat "that file" &gt;</c>, which copies it over the list Git prepared (see <see cref="RebasePlanText.SequenceEditor"/>).
/// New messages never pass through an editor either: the runner first makes a copy of the commit with the message (same tree,
/// parent and author, through <c>git commit-tree -F</c>, which keeps a message verbatim, <c>#</c> lines included), and the todo picks
/// that copy for a reword, or ends a squash with <c>fixup -C copy</c>, which takes the copy's message as it is. Every other
/// editor is <c>:</c>. Signing and hooks stay as the repository configures them. Nothing here pushes, and the only ref it writes
/// besides the rebased branch is its own backup, <c>refs/wpfstudio/rebase-backup/&lt;branch&gt;</c>.
/// </summary>
public sealed class RebasePlanRunner : IRebasePlanRunner
{
    public const string BackupPrefix = "refs/wpfstudio/rebase-backup/";

    public static string BackupRef(string branch) => BackupPrefix + branch;

    public async Task<RebasePlanRepository> ReadRepositoryAsync(string path, CancellationToken cancellationToken = default)
    {
        var directory = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (directory is null || !Directory.Exists(directory)) throw new InvalidOperationException("The workspace folder is no longer available.");
        var top = await Git(directory, ["rev-parse", "--show-toplevel"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (top.ExitCode != 0) throw new InvalidOperationException("This workspace is not in a Git repository.");
        var root = Path.GetFullPath(top.Output.TrimEnd('\r', '\n'));
        var branchTask = Git(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
        var headTask = Git(root, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken, allowFailure: true);
        var upstreamTask = Git(root, ["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], cancellationToken, allowFailure: true);
        var refsTask = Git(root, ["for-each-ref", "--format=%(refname)", "--count=2000", "refs/heads", "refs/remotes"], cancellationToken, allowFailure: true);
        var originHeadTask = Git(root, ["symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD"], cancellationToken, allowFailure: true);
        var countTask = Git(root, ["rev-list", "--count", "HEAD"], cancellationToken, allowFailure: true);
        var dirtyTask = IsDirtyAsync(root, cancellationToken);
        var stopTask = ReadStopAsync(root, cancellationToken);
        await Task.WhenAll(branchTask, headTask, upstreamTask, refsTask, originHeadTask, countTask, dirtyTask, stopTask).ConfigureAwait(false);

        var branchResult = await branchTask.ConfigureAwait(false);
        var branch = branchResult.ExitCode == 0 && branchResult.Output.Trim().Length > 0 ? branchResult.Output.Trim() : null;
        var head = await headTask.ConfigureAwait(false) is { ExitCode: 0 } headResult ? headResult.Output.Trim() : null;
        var upstream = await upstreamTask.ConfigureAwait(false) is { ExitCode: 0 } upstreamResult && upstreamResult.Output.Trim().Length > 0 ? upstreamResult.Output.Trim() : null;
        var refs = (await refsTask.ConfigureAwait(false)).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var locals = refs.Where(name => name.StartsWith("refs/heads/", StringComparison.Ordinal)).Select(name => name[11..]).ToList();
        // A remote's HEAD is a pointer to one of its branches, not a branch to rebase onto.
        var remotes = refs.Where(name => name.StartsWith("refs/remotes/", StringComparison.Ordinal) && !name.EndsWith("/HEAD", StringComparison.Ordinal)).Select(name => name[13..]).ToList();
        var originHead = await originHeadTask.ConfigureAwait(false) is { ExitCode: 0 } originResult && originResult.Output.Trim().Length > 0 ? originResult.Output.Trim() : null;
        var defaultBranch = originHead ?? new[] { "main", "master", "develop" }.FirstOrDefault(locals.Contains);
        var count = int.TryParse((await countTask.ConfigureAwait(false)).Output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var commits) ? commits : 0;
        string? backup = null;
        if (branch is not null)
        {
            var backupResult = await Git(root, ["rev-parse", "--verify", "--quiet", BackupRef(branch) + "^{commit}"], cancellationToken, allowFailure: true).ConfigureAwait(false);
            if (backupResult.ExitCode == 0) backup = backupResult.Output.Trim();
        }
        return new(root, branch, head, upstream, defaultBranch, locals, remotes, Math.Min(count, RebasePlanRules.MaxCommits),
            await dirtyTask.ConfigureAwait(false), await stopTask.ConfigureAwait(false), backup);
    }

    public async Task<RebasePlanRange> ReadRangeAsync(string root, RebasePlanOnto onto, int lastCount, CancellationToken cancellationToken = default)
    {
        var head = (await Git(root, ["rev-parse", "--verify", "HEAD^{commit}"], cancellationToken, allowFailure: true).ConfigureAwait(false)) is { ExitCode: 0 } headResult
            ? headResult.Output.Trim() : throw new InvalidOperationException("The branch has no commits yet.");
        string? upstream;
        bool baseUnchanged;
        string[] range;
        if (onto.Ref is null)
        {
            var total = int.Parse((await Git(root, ["rev-list", "--count", head], cancellationToken).ConfigureAwait(false)).Output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
            var count = Math.Clamp(lastCount, 1, Math.Min(total, RebasePlanRules.MaxCommits));
            // Every commit of the branch means rebasing from the root: there is no commit before the first one to start from.
            upstream = count >= total ? null : (await Git(root, ["rev-parse", "--verify", $"{head}~{count}^{{commit}}"], cancellationToken).ConfigureAwait(false)).Output.Trim();
            baseUnchanged = true;
            range = upstream is null ? [head] : [$"{upstream}..{head}"];
        }
        else
        {
            if (onto.Ref.StartsWith('-')) throw new InvalidOperationException("Choose a branch to rebase onto.");
            var resolved = await Git(root, ["rev-parse", "--verify", "--quiet", "--end-of-options", onto.Ref + "^{commit}"], cancellationToken, allowFailure: true).ConfigureAwait(false);
            if (resolved.ExitCode != 0) throw new InvalidOperationException($"\u201c{onto.Ref}\u201d no longer exists. Choose another branch.");
            upstream = resolved.Output.Trim();
            var mergeBase = await Git(root, ["merge-base", upstream, head], cancellationToken, allowFailure: true).ConfigureAwait(false);
            if (mergeBase.ExitCode != 0) throw new InvalidOperationException($"\u201c{onto.Ref}\u201d shares no history with this branch.");
            baseUnchanged = mergeBase.Output.Trim() == upstream;
            // --cherry-mark marks with = a change the target already has; Git's own todo would leave it out.
            range = ["--cherry-mark", "--right-only", $"{upstream}...{head}"];
        }
        var log = await Git(root, ["log", "--no-show-signature", "--topo-order", $"--max-count={RebasePlanRules.MaxCommits + 1}", RebasePlanParsing.LogFormat, .. range, "--"], cancellationToken).ConfigureAwait(false);
        var commits = RebasePlanParsing.ParseLog(log.Output).ToList();
        var truncated = commits.Count > RebasePlanRules.MaxCommits;
        if (truncated) commits.RemoveRange(RebasePlanRules.MaxCommits, commits.Count - RebasePlanRules.MaxCommits);
        commits.Reverse();
        if (commits.Count > 0)
        {
            // Commits no remote-tracking branch reaches are the unpushed ones; with no remotes, that is all of them.
            var unpushed = await Git(root, ["rev-list", head, .. upstream is null ? Array.Empty<string>() : ["^" + upstream], "--not", "--remotes"], cancellationToken).ConfigureAwait(false);
            var local = new HashSet<string>(unpushed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);
            commits = [.. commits.Select(commit => commit with { IsPushed = !local.Contains(commit.Id) })];
        }
        return new(head, upstream, baseUnchanged, commits, truncated);
    }

    public async Task<RebasePlanRunResult> StartAsync(RebasePlanRequest request, CancellationToken cancellationToken = default)
    {
        var root = request.Root;
        var context = new RebasePlanContext(request.Range.Commits, request.Range.BaseUnchanged, false, request.Autostash);
        if (RebasePlanRules.Preview(request.Steps, context).Problem is { } problem) throw new InvalidOperationException(problem);
        if (request.Range.IsTruncated) throw new InvalidOperationException($"The range has more than {RebasePlanRules.MaxCommits} commits. Rebase it from the command line.");
        if (await ReadStopAsync(root, cancellationToken).ConfigureAwait(false) is not null) throw new InvalidOperationException("A rebase is already in progress. Continue or abort it first.");
        var branch = await Git(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (branch.ExitCode != 0 || branch.Output.Trim() != request.Branch) throw new InvalidOperationException($"The current branch is no longer {request.Branch}. Open the form again.");
        var head = await Git(root, ["rev-parse", "--verify", "HEAD"], cancellationToken).ConfigureAwait(false);
        if (head.Output.Trim() != request.Range.HeadId) throw new InvalidOperationException("The branch has changed since the plan was made. Open the form again to plan with its new commits.");
        if (await IsDirtyAsync(root, cancellationToken).ConfigureAwait(false) && !request.Autostash)
            throw new InvalidOperationException("There are uncommitted changes. Tick \u201cStash my changes first and restore them after\u201d, or commit them first.");

        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-rebase-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var lines = RebasePlanRules.Todo(request.Steps);
            var copies = new Dictionary<RebasePlanTodoLine, string>(ReferenceEqualityComparer.Instance);
            foreach (var line in lines.Where(line => line.Message is not null))
                copies[line] = await CopyWithMessageAsync(root, folder, line.Commit, line.Message!, copies.Count, cancellationToken).ConfigureAwait(false);
            var todo = Path.Combine(folder, "git-rebase-todo");
            await File.WriteAllTextAsync(todo, RebasePlanRules.TodoText(lines, line => copies.TryGetValue(line, out var copy) ? copy : line.Commit.Id), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);

            // The backup is written before anything changes, so Undo can always put the branch back.
            await Git(root, ["update-ref", "-m", "WpfStudio: before rebase", BackupRef(request.Branch), request.Range.HeadId], cancellationToken).ConfigureAwait(false);
            var stashes = request.Autostash ? await StashCountAsync(root, cancellationToken).ConfigureAwait(false) : 0;
            var environment = new Dictionary<string, string> { ["GIT_SEQUENCE_EDITOR"] = RebasePlanText.SequenceEditor(todo, OperatingSystem.IsWindows()) };
            string[] arguments =
            [
                // The todo leaves out the commits it replaces with copies; that is intended, so a configured check must not refuse it.
                "-c", "rebase.missingCommitsCheck=ignore", "-c", "rebase.abbreviateCommands=false",
                // Picked messages are kept exactly as they are, # lines included, whatever commit.cleanup says; no editor runs to need cleaning.
                "-c", "commit.cleanup=verbatim",
                // Where Git writes comment lines of its own (a stop's message), they use a character no message line starts with.
                "-c", "core.commentChar=" + RebasePlanText.CommentCharFor(lines.Select(line => line.Message ?? line.Commit.Message)),
                "rebase", "--interactive", "--no-autosquash", "--empty=drop", request.Autostash ? "--autostash" : "--no-autostash",
                .. request.Range.UpstreamId is { } upstream ? new[] { upstream } : ["--root"]
            ];
            var result = await Git(root, arguments, cancellationToken, allowFailure: true, environment: environment).ConfigureAwait(false);
            return await FinishAsync(root, result, request.Autostash ? stashes : null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* A temporary file; the system cleans its temp folder. */ }
        }
    }

    public async Task<RebasePlanRunResult> ContinueAsync(string root, CancellationToken cancellationToken = default)
    {
        var stop = await ReadStopAsync(root, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("No rebase is in progress.");
        if (stop.ConflictedFiles.Count > 0) throw new InvalidOperationException("Resolve and stage every conflicted file first.");
        var stashes = stop.Progress.HasAutostash ? await StashCountAsync(root, cancellationToken).ConfigureAwait(false) : (int?)null;
        var result = await Git(root, ["-c", "rebase.missingCommitsCheck=ignore", .. await CommentCharAsync(root, stop, cancellationToken).ConfigureAwait(false), "rebase", "--continue"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        return await FinishAsync(root, result, stashes, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RebasePlanRunResult> SkipAsync(string root, CancellationToken cancellationToken = default)
    {
        var stop = await ReadStopAsync(root, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("No rebase is in progress.");
        var stashes = stop.Progress.HasAutostash ? await StashCountAsync(root, cancellationToken).ConfigureAwait(false) : (int?)null;
        var result = await Git(root, ["-c", "rebase.missingCommitsCheck=ignore", .. await CommentCharAsync(root, stop, cancellationToken).ConfigureAwait(false), "rebase", "--skip"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        return await FinishAsync(root, result, stashes, cancellationToken).ConfigureAwait(false);
    }

    public async Task AbortAsync(string root, CancellationToken cancellationToken = default)
    {
        if (await ReadStopAsync(root, cancellationToken).ConfigureAwait(false) is null) throw new InvalidOperationException("No rebase is in progress.");
        await Git(root, ["rebase", "--abort"], cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> UndoAsync(string root, string branch, CancellationToken cancellationToken = default)
    {
        if (await ReadStopAsync(root, cancellationToken).ConfigureAwait(false) is not null) throw new InvalidOperationException("A rebase is in progress. Abort it instead.");
        var current = await Git(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (current.ExitCode != 0 || current.Output.Trim() != branch) throw new InvalidOperationException($"Switch back to {branch} to undo its rebase.");
        var backup = await Git(root, ["rev-parse", "--verify", "--quiet", BackupRef(branch) + "^{commit}"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (backup.ExitCode != 0) throw new InvalidOperationException($"There is no backup of {branch} to go back to.");
        var id = backup.Output.Trim();
        // --keep moves the branch and its files back but refuses, changing nothing, when that would overwrite uncommitted changes.
        var reset = await Git(root, ["reset", "--keep", id], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (reset.ExitCode != 0) throw new InvalidOperationException("The branch was not moved because uncommitted changes would be overwritten. Commit or stash them, then undo again.\n" + reset.Display);
        return id;
    }

    public async Task<RebasePlanStop?> ReadStopAsync(string root, CancellationToken cancellationToken = default)
    {
        if (await StateFolderAsync(root, cancellationToken).ConfigureAwait(false) is not { } state) return null;
        var (folder, interactive) = state;
        var progress = RebasePlanParsing.ParseProgress(name =>
        {
            var file = Path.Combine(folder, name);
            try
            {
                return File.Exists(file) ? File.ReadAllText(file) : null;
            }
            catch (IOException)
            {
                return null;
            }
        }, interactive);
        var status = await Git(root, ["--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        var conflicts = status.ExitCode == 0 ? GitOutput.ParseStatus(status.Output).Where(change => change.IsConflict).Select(change => change.Path).ToList() : [];
        string? subject = null;
        if (progress.StoppedId is { } id && !id.StartsWith('-'))
        {
            var log = await Git(root, ["log", "-1", "--no-show-signature", "--format=%s", id, "--"], cancellationToken, allowFailure: true).ConfigureAwait(false);
            if (log.ExitCode == 0) subject = log.Output.Trim();
        }
        var kind = conflicts.Count > 0 ? RebasePlanStopKind.Conflict
            : progress.StoppedVerb is "edit" or "break" or "reword" || progress.StoppedVerb is null && progress.IsInteractive ? RebasePlanStopKind.Paused
            : RebasePlanStopKind.CommitFailed;
        return new(progress, kind, subject, conflicts);
    }

    private async Task<RebasePlanRunResult> FinishAsync(string root, RebasePlanGitResult result, int? stashesBefore, CancellationToken cancellationToken)
    {
        // A stop is not a failure: Git waits for the user, and the form shows why. Cancelling here would leave that unreported.
        var stop = await ReadStopAsync(root, CancellationToken.None).ConfigureAwait(false);
        if (stop is not null) return new(stop with { Output = result.Display }, result.Display);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Display.Length == 0 ? "Git could not rebase the branch." : result.Display);
        // When the stashed changes conflict with the result, Git keeps them in the stash and says so; the count shows it in any language.
        var conflicted = stashesBefore is { } before && await StashCountAsync(root, cancellationToken).ConfigureAwait(false) > before;
        return new(null, result.Display, conflicted);
    }

    /// <summary>
    /// The <c>-c core.commentChar=…</c> for continuing or skipping a rebase this runner started: the character it started with, worked
    /// out again from the same todo (the commands done and left), so Git removes its own comment lines and keeps the messages' <c>#</c>
    /// lines. A rebase started elsewhere keeps the repository's own setting, as the command line would.
    /// </summary>
    private static async Task<string[]> CommentCharAsync(string root, RebasePlanStop stop, CancellationToken cancellationToken)
    {
        if (stop.Progress is not { IsInteractive: true, Branch: { } branch, OriginalHeadId: { } original }) return [];
        var backup = await Git(root, ["rev-parse", "--verify", "--quiet", BackupRef(branch) + "^{commit}"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (backup.ExitCode != 0 || backup.Output.Trim() != original || await StateFolderAsync(root, cancellationToken).ConfigureAwait(false) is not { Interactive: true, Folder: var folder }) return [];
        string Read(string name)
        {
            try
            {
                var file = Path.Combine(folder, name);
                return File.Exists(file) ? File.ReadAllText(file) : "";
            }
            catch (IOException)
            {
                return "";
            }
        }
        var ids = RebasePlanParsing.CommandIds(Read("done") + "\n" + Read("git-rebase-todo")).Where(id => !id.StartsWith('-')).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) return [];
        var log = await Git(root, ["log", "--no-walk=unsorted", "--no-show-signature", "--format=%x1e%B", .. ids, "--"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (log.ExitCode != 0) return [];
        return ["-c", "core.commentChar=" + RebasePlanText.CommentCharFor(log.Output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))];
    }

    /// <summary>Git's rebase state folder and whether it is an interactive one (<c>rebase-merge</c>); null when no rebase is in progress.</summary>
    private static async Task<(string Folder, bool Interactive)?> StateFolderAsync(string root, CancellationToken cancellationToken)
    {
        var paths = await Git(root, ["rev-parse", "--git-path", "rebase-merge", "--git-path", "rebase-apply"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        if (paths.ExitCode != 0) return null;
        var lines = paths.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length > 0 && Path.GetFullPath(Path.Combine(root, lines[0])) is var merge && Directory.Exists(merge)) return (merge, true);
        // rebase-apply is also where git am keeps its state; only a rebase leaves "rebasing" there.
        if (lines.Length > 1 && Path.GetFullPath(Path.Combine(root, lines[1])) is var apply && File.Exists(Path.Combine(apply, "rebasing"))) return (apply, false);
        return null;
    }

    /// <summary>A copy of <paramref name="commit"/> with <paramref name="message"/>: the same tree, parent and author.</summary>
    private static async Task<string> CopyWithMessageAsync(string root, string folder, RebasePlanCommit commit, string message, int index, CancellationToken cancellationToken)
    {
        var file = Path.Combine(folder, $"message-{index}.txt");
        await File.WriteAllTextAsync(file, RebasePlanText.Normalize(message), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        var author = (await Git(root, ["show", "-s", "--no-show-signature", "--date=raw", "--format=%an%x00%ae%x00%ad", commit.Id, "--"], cancellationToken).ConfigureAwait(false)).Output.TrimEnd('\n').Split('\0');
        if (author.Length < 3) throw new InvalidOperationException($"Git did not describe the author of {commit.ShortId}.");
        var environment = new Dictionary<string, string> { ["GIT_AUTHOR_NAME"] = author[0], ["GIT_AUTHOR_EMAIL"] = author[1], ["GIT_AUTHOR_DATE"] = author[2].Trim() };
        string[] parent = commit.ParentCount == 0 ? [] : ["-p", commit.Id + "^"];
        var copy = await Git(root, ["commit-tree", commit.Id + "^{tree}", .. parent, "-F", file], cancellationToken, environment: environment).ConfigureAwait(false);
        return copy.Output.Trim();
    }

    private static async Task<bool> IsDirtyAsync(string root, CancellationToken cancellationToken)
    {
        var status = await Git(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        return status.ExitCode == 0 && status.Output.Length > 0;
    }

    private static async Task<int> StashCountAsync(string root, CancellationToken cancellationToken)
    {
        var list = await Git(root, ["stash", "list", "--format=%H"], cancellationToken, allowFailure: true).ConfigureAwait(false);
        return list.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private static Task<RebasePlanGitResult> Git(string root, IEnumerable<string> arguments, CancellationToken cancellationToken, bool allowFailure = false,
        IReadOnlyDictionary<string, string>? environment = null) => RebasePlanGit.RunAsync(root, arguments, cancellationToken, allowFailure, environment);
}
