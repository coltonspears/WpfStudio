using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>The Git calls the Worktrees section makes; the shell tests give it a fake.</summary>
public interface IGitWorktreeService
{
    /// <summary>Every worktree of the repository at <paramref name="root"/>, the main one first.</summary>
    Task<IReadOnlyList<GitWorktreeInfo>> ListWorktreesAsync(string root, CancellationToken cancellationToken);
    /// <summary>How many files are changed, staged or new in the worktree at <paramref name="worktreePath"/>.</summary>
    Task<int> CountWorktreeChangesAsync(string worktreePath, CancellationToken cancellationToken);
    /// <summary>
    /// Runs one <c>git worktree</c> command built by <see cref="GitWorktreeArguments"/> and returns what Git printed. A failure throws
    /// with Git's own message, credentials redacted.
    /// </summary>
    Task<string> RunWorktreeCommandAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

/// <summary>
/// Small Git CLI boundary. It never invokes a shell. Working files are discarded only by the explicit discard and reset
/// actions (GitService.Daily.cs), which the pane confirms first.
/// </summary>
public sealed partial class GitService : IGitRecoverRunner, IGitWorktreeService
{
    private const int OutputLimit = 2 * 1024 * 1024;
    private const string HistoryFormat = "--format=%H%x00%h%x00%an%x00%aI%x00%s%x00%D%x00%P%x00";
    private const string BinaryMessage = "Binary file — there is no text to compare.";
    private const string TooLargeMessage = "This file is larger than 2 MiB. Open it in the editor or use the terminal to compare it.";

    /// <summary>The files Git leaves while an operation is in progress, checked in this order.</summary>
    private static readonly (string Marker, GitOperation Operation)[] OperationMarkers =
    [
        ("rebase-merge", GitOperation.Rebase), ("rebase-apply", GitOperation.Rebase), ("MERGE_HEAD", GitOperation.Merge),
        ("CHERRY_PICK_HEAD", GitOperation.CherryPick), ("REVERT_HEAD", GitOperation.Revert)
    ];

    /// <param name="historyLimit">How many recent commits to include; the pane asks for more as the reader pages.</param>
    public async Task<GitSnapshot> LoadAsync(string? workspacePath, CancellationToken cancellationToken = default, int historyLimit = 50)
    {
        if (string.IsNullOrWhiteSpace(workspacePath)) return GitSnapshot.Unavailable("Open a solution or project to see its Git repository.");
        var directory = Directory.Exists(workspacePath) ? workspacePath : System.IO.Path.GetDirectoryName(workspacePath);
        if (directory is null || !Directory.Exists(directory)) return GitSnapshot.Unavailable("The workspace folder is no longer available.");
        GitResult discovery;
        try
        {
            discovery = await RunAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken, allowFailure: true);
        }
        catch (Win32Exception)
        {
            return GitSnapshot.Unavailable("Git was not found. Install Git for Windows, then restart WpfStudio.");
        }
        if (discovery.ExitCode != 0)
        {
            if (discovery.Error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
                return GitSnapshot.Unavailable("This workspace is not in a Git repository. Initialize or clone a repository in the terminal, then refresh.");
            throw new InvalidOperationException(GitDiagnosticSanitizer.Redact(discovery.Error.Trim()));
        }
        var root = System.IO.Path.GetFullPath(discovery.Output.TrimEnd('\r', '\n'));
        // A refresh follows every pane action, so its commands start together, and only the commit counts and the remote's
        // URL wait for the upstream. status is the only one that writes (the index's stat cache, when the lock is free), and
        // no other command here reads the index. log and the upstream lookup don't wait for the HEAD check: without a commit
        // they fail, and their results are dropped. Task.WhenAll reports the first failure in the order listed, which is the
        // order they used to run in, and leaves no process unobserved.
        var statusTask = RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken);
        var branchTask = RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, allowFailure: true);
        var branchListTask = RunAsync(root, ["for-each-ref", "--format=%(refname:short)", "refs/heads/"], cancellationToken);
        var hasHeadTask = HasHeadAsync(root, cancellationToken);
        var logTask = RunAsync(root, ["log", $"-{Math.Max(1, historyLimit)}", "--no-show-signature", "--decorate=full", HistoryFormat], cancellationToken, allowFailure: true, readOnly: true);
        var upstreamTask = RunAsync(root, ["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], cancellationToken, allowFailure: true);
        var remoteNamesTask = GetRemoteNamesAsync(root, cancellationToken);
        var operationTask = GetOperationAsync(root, cancellationToken);
        var dailyTask = LoadDailyAsync(root, cancellationToken);
        await Task.WhenAll(statusTask, branchTask, branchListTask, hasHeadTask, logTask, upstreamTask, remoteNamesTask, operationTask, dailyTask);

        var branchResult = await branchTask;
        var branch = branchResult.ExitCode == 0 ? branchResult.Output.Trim() : "Detached HEAD";
        var branches = (await branchListTask).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hasHead = await hasHeadTask;
        GitCommit[] history = [];
        string? upstream = null;
        var tracking = hasHead ? "No upstream configured" : "No commits yet";
        Task<GitResult>? countsTask = null;
        if (hasHead)
        {
            history = [.. GitOutput.ParseHistory((await logTask).EnsureSuccess().Output)];
            var upstreamResult = await upstreamTask;
            if (upstreamResult.ExitCode == 0)
            {
                upstream = upstreamResult.Output.Trim();
                countsTask = RunAsync(root, ["rev-list", "--left-right", "--count", "HEAD...@{upstream}"], cancellationToken);
            }
        }
        var remoteName = PickRemote(await remoteNamesTask, upstream);
        var remoteTask = ResolveRemoteAsync(root, remoteName, cancellationToken);
        await Task.WhenAll(countsTask ?? Task.CompletedTask, remoteTask);
        int ahead = 0, behind = 0;
        if (countsTask is not null)
        {
            var parts = (await countsTask).Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            tracking = $"{upstream} · {parts[0]} ahead · {parts[1]} behind";
            _ = int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out ahead);
            _ = int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out behind);
        }
        var changes = GitOutput.ParseStatus((await statusTask).Output);
        return new(root, branch, upstream, tracking, changes, branches, history,
            changes.Count == 0 ? "Working tree clean" : $"{changes.Count} changed file{(changes.Count == 1 ? "" : "s")}", await remoteTask, await operationTask,
            remoteName, ahead, behind) { Daily = await dailyTask };
    }

    /// <summary>The web location of the upstream's remote, else origin, else the only remote.</summary>
    public async Task<GitRemote?> GetRemoteAsync(string root, string? upstream, CancellationToken cancellationToken = default) =>
        await ResolveRemoteAsync(root, PickRemote(await GetRemoteNamesAsync(root, cancellationToken), upstream), cancellationToken);

    private static async Task<string[]> GetRemoteNamesAsync(string root, CancellationToken cancellationToken) =>
        (await RunAsync(root, ["remote"], cancellationToken, allowFailure: true, readOnly: true)).Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? PickRemote(string[] names, string? upstream)
    {
        var preferred = upstream?.Split('/', 2)[0];
        return names.FirstOrDefault(n => n == preferred) ?? names.FirstOrDefault(n => n == "origin") ?? (names.Length == 1 ? names[0] : null);
    }

    private static async Task<GitRemote?> ResolveRemoteAsync(string root, string? name, CancellationToken cancellationToken)
    {
        if (name is null) return null;
        var url = await RunAsync(root, ["remote", "get-url", "--", name], cancellationToken, allowFailure: true, readOnly: true);
        return url.ExitCode == 0 ? GitRemote.Parse(url.Output.Trim()) : null;
    }

    // ------------------------------------------------------------------ DevOps

    /// <summary>
    /// The token Git uses for <paramref name="httpsUrl"/>, read with <c>git credential fill</c>: what Git Credential Manager stored when
    /// the repository was cloned or last fetched (an Entra token for Azure Repos, an OAuth token for GitHub). Without
    /// <paramref name="interactive"/> nothing is shown and null means none is stored; with it, Git Credential Manager may show its
    /// sign-in window. The answer is never logged or shown.
    /// </summary>
    public async Task<string?> GetCredentialTokenAsync(string root, string httpsUrl, bool interactive, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(httpsUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https") throw new ArgumentException("Credentials are read for HTTPS addresses only.", nameof(httpsUrl));
        GitResult result;
        try
        {
            result = await RunAsync(root, ["credential", "fill"], cancellationToken, allowFailure: true, input: $"url={uri.AbsoluteUri}\n\n", signIn: interactive);
        }
        catch (Win32Exception)
        {
            return null;
        }
        if (result.ExitCode != 0) return null;
        foreach (var line in result.Output.Split('\n'))
            if (line.StartsWith("password=", StringComparison.Ordinal) && line.Length > 9) return line[9..].TrimEnd('\r');
        return null;
    }

    /// <summary>Pushes <paramref name="branch"/> to <paramref name="remote"/> and makes it the branch's upstream.</summary>
    public async Task<string> PublishBranchAsync(string root, string remote, string branch, CancellationToken cancellationToken = default, bool signIn = false)
    {
        await RequireBranchNameAsync(root, branch, cancellationToken);
        if (string.IsNullOrWhiteSpace(remote) || remote.StartsWith('-')) throw new InvalidOperationException("This repository has no remote to publish to.");
        return (await RunAsync(root, ["push", "--set-upstream", remote, "refs/heads/" + branch + ":refs/heads/" + branch], cancellationToken, signIn: signIn)).Display;
    }

    /// <summary>
    /// Switches to a pull request's source branch: fetches it from <paramref name="remote"/>, then switches to the local branch of
    /// that name, creating it to track the remote one when there is none. A request from a fork is fetched from the pull request's
    /// own ref (<paramref name="pullRef"/>) into <paramref name="localName"/>. Needs a clean working tree, like every switch.
    /// </summary>
    public async Task<string> CheckoutPullRequestAsync(string root, string remote, string branch, string? pullRef, string localName, CancellationToken cancellationToken = default, bool signIn = false)
    {
        await RequireBranchNameAsync(root, localName, cancellationToken);
        if (string.IsNullOrWhiteSpace(remote) || remote.StartsWith('-')) throw new InvalidOperationException("This repository has no remote to fetch the pull request from.");
        await RequireCleanAsync(root, cancellationToken);
        var output = new StringBuilder();
        string start;
        if (pullRef is not null)
        {
            if (!pullRef.StartsWith("refs/pull/", StringComparison.Ordinal) || pullRef.Contains(':', StringComparison.Ordinal)) throw new InvalidOperationException("The pull request reference is not valid.");
            // A fork's branch is not on this remote, so there is nothing to track: the local branch starts at what was fetched.
            output.AppendLine((await RunAsync(root, ["fetch", remote, pullRef], cancellationToken, signIn: signIn)).Display);
            start = "FETCH_HEAD";
        }
        else
        {
            await RequireBranchNameAsync(root, branch, cancellationToken);
            output.AppendLine((await RunAsync(root, ["fetch", remote, $"+refs/heads/{branch}:refs/remotes/{remote}/{branch}"], cancellationToken, signIn: signIn)).Display);
            start = $"{remote}/{branch}";
        }
        var exists = (await RunAsync(root, ["rev-parse", "--verify", "--quiet", "refs/heads/" + localName], cancellationToken, allowFailure: true)).ExitCode == 0;
        string[] arguments = exists ? ["switch", "--no-guess", "--", localName]
            : pullRef is null ? ["switch", "--no-guess", "-c", localName, "--track", start] : ["switch", "--no-guess", "--no-track", "-c", localName, start];
        output.Append((await RunAsync(root, arguments, cancellationToken)).Display);
        if (exists) output.Append("\nThe local branch already existed and was not moved. Pull, or merge the fetched commits, to bring it up to date.");
        return output.ToString().Trim();
    }

    /// <summary>Subjects of the commits on <paramref name="source"/> that <paramref name="target"/> (on the remote, else locally) lacks, oldest first.</summary>
    public async Task<IReadOnlyList<string>> GetCommitSubjectsAsync(string root, string? remote, string target, string source, CancellationToken cancellationToken = default)
    {
        foreach (var baseRef in new[] { remote is null ? null : $"refs/remotes/{remote}/{target}", "refs/heads/" + target }.OfType<string>())
        {
            if ((await RunAsync(root, ["rev-parse", "--verify", "--quiet", baseRef], cancellationToken, allowFailure: true, readOnly: true)).ExitCode != 0) continue;
            var log = await RunAsync(root, ["log", "--reverse", "-50", "--no-show-signature", "--format=%s%x00", $"{baseRef}..refs/heads/{source}", "--"], cancellationToken, allowFailure: true, readOnly: true);
            return log.ExitCode != 0 ? [] : log.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        return [];
    }

    private static async Task RequireBranchNameAsync(string root, string branch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-')) throw new InvalidOperationException("Enter a valid branch name.");
        var check = await RunAsync(root, ["check-ref-format", "--branch", branch], cancellationToken, allowFailure: true, readOnly: true);
        if (check.ExitCode != 0) throw new InvalidOperationException($"\"{branch}\" is not a valid branch name.");
    }

    public async Task<GitOperation> GetOperationAsync(string root, CancellationToken cancellationToken = default)
    {
        // One rev-parse resolves every marker, printing a line for each in the order asked.
        var result = await RunAsync(root, ["rev-parse", .. OperationMarkers.SelectMany(x => new[] { "--git-path", x.Marker })], cancellationToken, allowFailure: true, readOnly: true);
        if (result.ExitCode != 0) return GitOperation.None;
        var paths = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var (path, (_, operation)) in paths.Zip(OperationMarkers))
        {
            var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, path));
            if (File.Exists(full) || Directory.Exists(full)) return operation;
        }
        return GitOperation.None;
    }

    /// <summary>
    /// What a repository answers the same for every file of it: where it is, the commit HEAD names, and its remote. One pass over the
    /// open editors shares these, so the questions are put to Git once per repository instead of once per file.
    /// </summary>
    public sealed class FileBasePass
    {
        internal System.Collections.Concurrent.ConcurrentDictionary<string, Task<string?>> Roots { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal System.Collections.Concurrent.ConcurrentDictionary<string, Task<(string? Head, GitRemote? Remote)>> Repositories { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The committed version of a working file for the editor's change margin and blame; null outside a repository.</summary>
    /// <param name="known">The file's previous answer. It is returned again when HEAD still names the commit it was read from, without asking Git for the file.</param>
    public async Task<GitFileBase?> GetFileBaseAsync(string filePath, CancellationToken cancellationToken = default, FileBasePass? pass = null, GitFileBase? known = null)
    {
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(filePath));
        if (directory is null || !Directory.Exists(directory)) return null;
        var root = await (pass?.Roots.GetOrAdd(directory, path => FindRootAsync(path, cancellationToken)) ?? FindRootAsync(directory, cancellationToken));
        if (root is null) return null;
        var relative = System.IO.Path.GetRelativePath(root, System.IO.Path.GetFullPath(filePath)).Replace('\\', '/');
        if (relative.StartsWith("../", StringComparison.Ordinal)) return null;
        var (head, remote) = await (pass?.Repositories.GetOrAdd(root, path => ReadRepositoryAsync(path, cancellationToken)) ?? ReadRepositoryAsync(root, cancellationToken));
        // The committed text of a path changes only when HEAD moves to another commit.
        if (known is not null && known.HeadCommit == head && known.RelativePath == relative && string.Equals(known.Root, root, StringComparison.OrdinalIgnoreCase))
            return known.Remote == remote ? known : known with { Remote = remote };
        // Committed means present in HEAD. A newly staged file is in the index only, so all its lines are additions.
        // One read answers both questions: the blob fails to read exactly when HEAD has no such file, so no separate existence check.
        var tracked = false;
        string? text = null;
        if (head is not null)
        {
            try
            {
                var blob = await RunAsync(root, ["cat-file", "blob", $"HEAD:{relative}"], cancellationToken, allowFailure: true, readOnly: true, fileContent: true);
                tracked = blob.ExitCode == 0;
                text = tracked ? blob.Output : null;
            }
            // Only an existing blob can be too large to read.
            catch (GitOutputLimitException)
            {
                tracked = true;
                text = null;
            }
            if (IsBinary(text)) text = null;
        }
        return new(root, relative, text, tracked, head, remote);
    }

    private static async Task<string?> FindRootAsync(string directory, CancellationToken cancellationToken)
    {
        GitResult discovery;
        try
        {
            discovery = await RunAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken, allowFailure: true, readOnly: true);
        }
        catch (Win32Exception)
        {
            return null;
        }
        return discovery.ExitCode != 0 ? null : System.IO.Path.GetFullPath(discovery.Output.TrimEnd('\r', '\n'));
    }

    private async Task<(string? Head, GitRemote? Remote)> ReadRepositoryAsync(string root, CancellationToken cancellationToken)
    {
        // HEAD does not depend on the upstream or the remote, so it is read alongside them.
        var headTask = RunAsync(root, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken, allowFailure: true, readOnly: true);
        var upstream = await RunAsync(root, ["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], cancellationToken, allowFailure: true, readOnly: true);
        var remote = await GetRemoteAsync(root, upstream.ExitCode == 0 ? upstream.Output.Trim() : null, cancellationToken);
        var head = await headTask;
        return (head.ExitCode == 0 ? head.Output.Trim() : null, remote);
    }

    /// <summary>Blame for the editor's current (possibly unsaved) text, so line numbers match the buffer.</summary>
    /// <param name="encoding">The encoding the file is stored in. Git compares bytes, so a buffer sent as UTF-8 would show every
    /// line with a letter outside ASCII of a code-page file as not committed yet.</param>
    public async Task<IReadOnlyList<BlameLine>> BlameAsync(string root, string relativePath, string contents, CancellationToken cancellationToken = default, Encoding? encoding = null)
    {
        ValidatePaths(root, [relativePath]);
        var result = await RunAsync(root, ["blame", "--porcelain", "--contents", "-", "--", relativePath], cancellationToken, input: contents, readOnly: true, inputEncoding: encoding);
        return GitBlame.Parse(result.Output);
    }

    /// <summary>Merges a branch into the current one. Conflicts are not an error: they are left for the resolver.</summary>
    public async Task<string> MergeAsync(string root, string branch, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-')) throw new InvalidOperationException("Choose a branch to merge.");
        await RequireCleanAsync(root, cancellationToken);
        if (await RevParseAsync(root, branch, cancellationToken) is { } source)
            await RequireTreeUnobstructedAsync(root, source, "Merging " + branch, cancellationToken);
        var result = await RunAsync(root, ["merge", "--no-edit", "--no-ff", "--", branch], cancellationToken, allowFailure: true);
        if (result.ExitCode == 0) return result.Display;
        if (await GetOperationAsync(root, cancellationToken) == GitOperation.Merge)
            return result.Display + "\nResolve the conflicts, then choose Continue. Abort returns the branch to where it was.";
        throw new InvalidOperationException(result.Display);
    }

    public async Task<string> AbortOperationAsync(string root, CancellationToken cancellationToken = default)
    {
        var operation = await GetOperationAsync(root, cancellationToken);
        string[] arguments = operation switch
        {
            GitOperation.Merge => ["merge", "--abort"], GitOperation.Rebase => ["rebase", "--abort"],
            GitOperation.CherryPick => ["cherry-pick", "--abort"], GitOperation.Revert => ["revert", "--abort"],
            _ => throw new InvalidOperationException("No merge, rebase, cherry-pick or revert is in progress.")
        };
        return (await RunAsync(root, arguments, cancellationToken)).Display;
    }

    /// <summary>Commits a resolved merge, or continues a rebase, cherry-pick or revert, keeping Git's prepared message.</summary>
    public async Task<string> ContinueOperationAsync(string root, CancellationToken cancellationToken = default)
    {
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken)).Output);
        if (status.Any(change => change.IsConflict)) throw new InvalidOperationException("Resolve and stage every conflicted file first.");
        var operation = await GetOperationAsync(root, cancellationToken);
        // GIT_EDITOR=":" (set by noEditor) is Git's own "accept the prepared message" editor on every platform.
        string[] arguments = operation switch
        {
            GitOperation.Merge => ["commit", "--no-edit"],
            GitOperation.Rebase => ["rebase", "--continue"],
            GitOperation.CherryPick => ["cherry-pick", "--continue"],
            GitOperation.Revert => ["revert", "--continue"],
            _ => throw new InvalidOperationException("No merge, rebase, cherry-pick or revert is in progress.")
        };
        var result = await RunAsync(root, arguments, cancellationToken, allowFailure: true, noEditor: true);
        if (result.ExitCode != 0 && await GetOperationAsync(root, cancellationToken) == GitOperation.None) throw new InvalidOperationException(result.Display);
        return result.Display;
    }

    public async Task<GitConflictFile> ReadConflictAsync(string root, GitChange change, CancellationToken cancellationToken = default)
    {
        ValidatePaths(root, [change.Path]);
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, change.Path));
        var file = await ReadWorkingFileAsync(path, cancellationToken);
        if (file.Text is null) throw new InvalidOperationException(file.Message ?? "The conflicted file was deleted on one side. Choose a side in the terminal (git add or git rm).");
        return new(root, change.Path, path, file.Text, MergeConflicts.Parse(file.Text));
    }

    /// <summary>Writes the resolved text and stages it, unless the file changed since it was read.</summary>
    public async Task<string> ResolveConflictAsync(GitConflictFile conflict, string resolved, CancellationToken cancellationToken = default)
    {
        ValidatePaths(conflict.Root, [conflict.RelativePath]);
        var current = await ReadWorkingFileAsync(conflict.FullPath, cancellationToken);
        if (current.Text != conflict.Text) throw new InvalidOperationException("The file changed since the conflicts were loaded. Reload it and resolve again.");
        if (MergeConflicts.Parse(resolved).Count > 0) throw new InvalidOperationException("The result still contains conflict markers.");
        // Write the file back in the encoding it was read in (UTF-16 stays UTF-16; a UTF-8 mark is kept only if present).
        var bytes = await File.ReadAllBytesAsync(conflict.FullPath, cancellationToken);
        await File.WriteAllTextAsync(conflict.FullPath, resolved, WpfStudio.Core.Text.TextEncoding.Detect(bytes), cancellationToken);
        return (await RunAsync(conflict.Root, ["add", "--", conflict.RelativePath], cancellationToken)).Display;
    }

    public async Task<string> StageAsync(string root, GitChange? change, CancellationToken cancellationToken = default)
    {
        var paths = change is null ? ["."] : ChangePaths(root, change);
        return (await RunAsync(root, ["add", "--all", "--", .. paths], cancellationToken)).Display;
    }

    public async Task<string> UnstageAsync(string root, GitChange? change, CancellationToken cancellationToken = default)
    {
        var paths = change is null ? ["."] : ChangePaths(root, change);
        // In an unborn repository there is no HEAD to restore from. --cached changes only the index.
        var arguments = await HasHeadAsync(root, cancellationToken)
            ? new[] { "restore", "--staged", "--" }.Concat(paths).ToArray()
            : new[] { "rm", "--cached", "--force", "-r", "--" }.Concat(paths).ToArray();
        return (await RunAsync(root, arguments, cancellationToken)).Display;
    }

    public async Task<string> CommitAsync(string root, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message)) throw new InvalidOperationException("Write a commit message first.");
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken)).Output);
        if (status.Any(x => x.IsConflict)) throw new InvalidOperationException("Resolve all merge conflicts before committing.");
        if (!status.Any(x => x.IsStaged)) throw new InvalidOperationException("Stage at least one change before committing.");
        return (await RunAsync(root, ["commit", "--file=-"], cancellationToken, input: message)).Display;
    }

    /// <summary>
    /// Reads a working-tree or staged change: Git's patch plus both file versions for the side-by-side view.
    /// Staged compares HEAD with the index; working compares the index (or HEAD for conflicts) with the file on disk.
    /// </summary>
    public async Task<GitDiff> GetDiffAsync(string root, GitChange change, bool staged, CancellationToken cancellationToken = default)
    {
        var paths = ChangePaths(root, change);
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, change.Path));
        if (!staged && change.IndexStatus == '?')
        {
            var file = await ReadWorkingFileAsync(path, cancellationToken);
            return new($"New file · {change.Path}", path, file.Text ?? file.Message ?? "", null, file.Text,
                "Not tracked", "Working tree", file.Message);
        }
        var result = await RunAsync(root, ["diff", "--no-ext-diff", "--no-textconv", "--unified=3", .. (staged ? new[] { "--cached" } : []), "--", .. paths], cancellationToken, readOnly: true);
        var patch = string.IsNullOrWhiteSpace(result.Output) ? "No text differences. File metadata or submodule state may have changed." : result.Output;
        string? before = null, after = null, message = null;
        // A conflicted path has no single staged version, so both lists compare HEAD with the file and its markers.
        var oldLabel = staged && !change.IsConflict ? "Last commit (HEAD)" : change.IsConflict || !change.IsStaged ? "Last commit (HEAD)" : "Staged";
        var newLabel = change.IsConflict ? "Working tree (conflicted)" : staged ? "Staged" : "Working tree";
        try
        {
            if (staged && !change.IsConflict)
            {
                if (change.IndexStatus is not ('A' or 'C')) before = await ReadBlobAsync(root, $"HEAD:{change.OriginalPath ?? change.Path}", cancellationToken);
                if (change.IndexStatus != 'D') after = await ReadBlobAsync(root, $":0:{change.Path}", cancellationToken);
            }
            else
            {
                before = await ReadBlobAsync(root, change.IsConflict ? $"HEAD:{change.Path}" : $":0:{change.Path}", cancellationToken);
                if (change.WorkTreeStatus != 'D' || change.IsConflict)
                {
                    var file = await ReadWorkingFileAsync(path, cancellationToken);
                    after = file.Text;
                    message = file.Message;
                }
            }
        }
        catch (GitOutputLimitException)
        {
            message = TooLargeMessage;
        }
        if (message is null && (IsBinary(before) || IsBinary(after))) message = BinaryMessage;
        if (message is null && before is null && after is null) message = "There is no text to compare for this change. It may be a submodule or a special file.";
        if (message is not null) before = after = null;
        return new($"{(staged ? "Staged" : "Working tree")} · {change.Path}", path, patch, before, after, oldLabel, newLabel, message);
    }

    /// <summary>The whole patch of a commit as Git shows it.</summary>
    public async Task<GitDiff> GetCommitDiffAsync(string root, string id, CancellationToken cancellationToken = default)
    {
        RequireCommitId(id);
        var result = await RunAsync(root, ["show", "--no-ext-diff", "--no-textconv", "--no-show-signature", "--format=fuller", "--stat", "--patch", id, "--"], cancellationToken, readOnly: true);
        return new($"Commit · {id[..8]}", root, result.Output);
    }

    /// <summary>Loads older commits for paging through history.</summary>
    public async Task<IReadOnlyList<GitCommit>> LoadHistoryAsync(string root, int skip, int count, CancellationToken cancellationToken = default)
    {
        var log = await RunAsync(root, ["log", $"--skip={Math.Max(0, skip)}", $"-{Math.Max(1, count)}", "--no-show-signature", "--decorate=full", HistoryFormat], cancellationToken, readOnly: true);
        return GitOutput.ParseHistory(log.Output);
    }

    /// <summary>Reads a commit's full message, authorship and the files it changed relative to its first parent.</summary>
    public async Task<GitCommitDetails> GetCommitDetailsAsync(string root, string id, CancellationToken cancellationToken = default)
    {
        RequireCommitId(id);
        var header = await RunAsync(root, ["show", "-s", "--no-show-signature", "--format=%H%x00%P%x00%an%x00%ae%x00%aI%x00%cn%x00%cI%x00%B", id, "--"], cancellationToken, readOnly: true);
        var fields = header.Output.Split('\0');
        if (fields.Length < 8) throw new InvalidOperationException("Git returned an invalid commit record.");
        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // A merge is shown against its first parent, like most code review tools; a root commit against the empty tree.
        string[] range = parents.Length == 0 ? ["--root", id] : [parents[0], id];
        var names = await RunAsync(root, ["diff-tree", "-r", "-M", "-z", "--no-commit-id", "--no-ext-diff", "--name-status", .. range, "--"], cancellationToken, readOnly: true);
        var counts = await RunAsync(root, ["diff-tree", "-r", "-M", "-z", "--no-commit-id", "--no-ext-diff", "--numstat", .. range, "--"], cancellationToken, readOnly: true);
        return new(fields[0].Trim(), parents, fields[2], fields[3], fields[4], fields[5], fields[6], fields[7].TrimEnd('\r', '\n'),
            GitOutput.ParseCommitFiles(names.Output, counts.Output));
    }

    /// <summary>Both versions of one file in a commit, compared with the commit's first parent.</summary>
    public async Task<GitDiff> GetCommitFileDiffAsync(string root, GitCommitDetails commit, GitCommitFile file, CancellationToken cancellationToken = default)
    {
        RequireCommitId(commit.Id);
        ValidatePaths(root, file.OriginalPath is null ? new[] { file.Path } : [file.Path, file.OriginalPath]);
        var parent = commit.Parents.Count > 0 ? commit.Parents[0] : null;
        string? before = null, after = null, message = file.IsBinary ? BinaryMessage : null;
        if (message is null)
        {
            try
            {
                if (parent is not null && file.Status != 'A') before = await ReadBlobAsync(root, $"{parent}:{file.OriginalPath ?? file.Path}", cancellationToken);
                if (file.Status != 'D') after = await ReadBlobAsync(root, $"{commit.Id}:{file.Path}", cancellationToken);
            }
            catch (GitOutputLimitException)
            {
                message = TooLargeMessage;
            }
            if (message is null && (IsBinary(before) || IsBinary(after))) message = BinaryMessage;
            if (message is null && before is null && after is null) message = "There is no text to compare for this entry. It may be a submodule or a special file.";
            if (message is not null) before = after = null;
        }
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, file.Path));
        return new($"{commit.ShortId} · {file.Path}", path, "", before, after,
            parent is null ? "Empty (root commit)" : $"Parent {parent[..Math.Min(8, parent.Length)]}", $"Commit {commit.Id[..Math.Min(8, commit.Id.Length)]}", message);
    }

    /// <param name="signIn">
    /// Lets Git Credential Manager show its sign-in window (Microsoft Entra for Azure DevOps, a browser for GitHub).
    /// Without it, network operations use only stored credentials and never prompt.
    /// </param>
    public async Task<string> FetchAsync(string root, CancellationToken cancellationToken = default, bool signIn = false) =>
        (await RunAsync(root, ["fetch"], cancellationToken, signIn: signIn)).Display;

    public async Task<string> PullAsync(string root, CancellationToken cancellationToken = default, bool signIn = false)
    {
        await RequireCleanAsync(root, cancellationToken);
        await RequirePullUnobstructedAsync(root, signIn, cancellationToken);
        return (await RunAsync(root, ["pull", "--ff-only"], cancellationToken, signIn: signIn)).Display;
    }

    public async Task<string> PushAsync(string root, CancellationToken cancellationToken = default, bool signIn = false) =>
        (await RunAsync(root, ["push"], cancellationToken, signIn: signIn)).Display;

    public async Task<string> SwitchBranchAsync(string root, string branch, bool create = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-')) throw new InvalidOperationException("Enter a valid branch name.");
        await RunAsync(root, ["check-ref-format", "--branch", branch], cancellationToken);
        await RequireCleanAsync(root, cancellationToken);
        if (!create && await RevParseAsync(root, "refs/heads/" + branch, cancellationToken) is { } target)
            await RequireTreeUnobstructedAsync(root, target, "Switching to " + branch, cancellationToken);
        return (await RunAsync(root, create ? ["switch", "--no-guess", "-c", branch] : ["switch", "--no-guess", "--", branch], cancellationToken)).Display;
    }

    private async Task RequireCleanAsync(string root, CancellationToken cancellationToken)
    {
        // Untracked files don't count: Git refuses by itself, keeping the file, if an operation would overwrite one.
        var status = await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken);
        if (GitOutput.ParseStatus(status.Output).Count != 0)
            throw GitLocalChanges.Create();
    }

    private async Task<bool> HasHeadAsync(string root, CancellationToken cancellationToken) =>
        (await RunAsync(root, ["rev-parse", "--verify", "HEAD"], cancellationToken, allowFailure: true)).ExitCode == 0;

    private static string[] ChangePaths(string root, GitChange change) =>
        ValidatePaths(root, change.OriginalPath is null ? new[] { change.Path } : [change.Path, change.OriginalPath]);

    private static string[] ValidatePaths(string root, string[] paths)
    {
        foreach (var path in paths)
            _ = WpfStudio.Core.IO.RepositoryPath.ResolveContained(root, path);
        return paths;
    }

    private static void RequireCommitId(string id)
    {
        if (id.Length is not (40 or 64) || id.Any(c => !Uri.IsHexDigit(c))) throw new ArgumentException("A full commit ID is required.", nameof(id));
    }

    private static bool IsBinary(string? text) => text is not null && text.Contains('\0');

    /// <summary>Reads a blob such as <c>HEAD:path</c> or <c>:0:path</c>; null when that version does not exist.</summary>
    private static async Task<string?> ReadBlobAsync(string root, string spec, CancellationToken cancellationToken)
    {
        var result = await RunAsync(root, ["cat-file", "blob", spec], cancellationToken, allowFailure: true, readOnly: true, fileContent: true);
        return result.ExitCode == 0 ? result.Output : null;
    }

    private static async Task<(string? Text, string? Message)> ReadWorkingFileAsync(string path, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path)) return (null, "This entry is a folder or submodule. There is no text to compare.");
        if (!File.Exists(path)) return (null, null);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, true);
        if (stream.Length > OutputLimit) return (null, TooLargeMessage);
        var bytes = new byte[stream.Length];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
        if (bytes.AsSpan(0, count).Contains((byte)0)) return (null, BinaryMessage);
        // Read as a committed version of it is, and as the editor reads it, so an unchanged file compares equal.
        return (WpfStudio.Core.Text.TextEncoding.Decode(bytes[..count]).Text, null);
    }

    /// <param name="readOnly">Adds --no-optional-locks so background reads never hold the index lock a user action needs.</param>
    private static async Task<GitResult> RunAsync(string directory, IEnumerable<string> arguments, CancellationToken cancellationToken,
        bool allowFailure = false, string? input = null, bool readOnly = false, bool signIn = false, bool noEditor = false,
        bool fileContent = false, Encoding? inputEncoding = null, bool raw = false, bool literalPathspecs = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            // A file's content arrives as its bytes, one character each, to be read below as the editor reads the file.
            // A raw command (a patch) passes bytes through unchanged both ways, one character each.
            StandardOutputEncoding = fileContent || raw ? Encoding.Latin1 : Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            // A code page is used as it is; anything else is sent as UTF-8 without a byte order mark, as it always was.
            StandardInputEncoding = raw ? Encoding.Latin1 : inputEncoding is null || WpfStudio.Core.Text.TextEncoding.IsUnicode(inputEncoding) ? new UTF8Encoding(false) : inputEncoding
        };
        if (readOnly) start.ArgumentList.Add("--no-optional-locks");
        // Stash relies on pathspec magic of its own, which literal pathspecs break; it takes no paths from WpfStudio.
        foreach (var argument in new[] { "--no-pager", literalPathspecs ? "--literal-pathspecs" : "--noglob-pathspecs", "-c", "core.quotepath=false", "-c", "color.ui=false", "-c", "credential.interactive=" + (signIn ? "auto" : "never") }.Concat(arguments))
            start.ArgumentList.Add(argument);
        // There is no console to type into. Sign-in uses Git Credential Manager's own window instead.
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = signIn ? "Auto" : "Never";
        // GIT_EDITOR overrides core.editor, and Git never launches the editor ":".
        if (noEditor)
        {
            start.Environment["GIT_EDITOR"] = ":";
            start.Environment["GIT_SEQUENCE_EDITOR"] = ":";
        }
        // A developer's shell tracing preferences must not leak HTTP credentials
        // into this pane's operation log.
        foreach (var trace in new[] { "GIT_TRACE", "GIT_TRACE_CURL", "GIT_CURL_VERBOSE", "GIT_TRACE_PACKET", "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF" })
            start.Environment[trace] = "0";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not start.");
        var outputTask = ReadBoundedAsync(process.StandardOutput);
        var errorTask = ReadBoundedAsync(process.StandardError);
        try
        {
            try
            {
                if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
                process.StandardInput.Close();
            }
            catch (IOException) { /* Git stopped reading, usually because it failed. Its exit code and stderr say why. */ }
            await process.WaitForExitAsync(cancellationToken);
        }
        catch
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception kill) when (kill is InvalidOperationException or System.ComponentModel.Win32Exception) { /* Exited meanwhile; the original failure is what matters. */ }
            await process.WaitForExitAsync(CancellationToken.None);
            // A hook's MSYS children are not in the tree Kill walks, and they can hold these pipes until they finish. Cancelling does not wait for them.
            try
            {
                await Task.WhenAll(outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
                outputTask.Forget();
                errorTask.Forget();
            }
            throw;
        }
        var output = await outputTask;
        var error = await errorTask;
        if (output.Truncated || error.Truncated) throw new GitOutputLimitException();
        var text = output.Text;
        // The reader follows a byte order mark by itself, and then the text is already what the file says. Otherwise the bytes are
        // decoded by the editor's rule: UTF-8 when they are valid UTF-8, else the code page. Read as UTF-8 regardless, the committed
        // text of a code-page file differed from the editor's in every letter outside ASCII, so unchanged lines were marked as
        // changed and reverting one put a replacement character into the document.
        if (fileContent && process.StandardOutput.CurrentEncoding.CodePage == Encoding.Latin1.CodePage)
            text = WpfStudio.Core.Text.TextEncoding.Decode(Encoding.Latin1.GetBytes(text)).Text;
        var result = new GitResult(process.ExitCode, text, error.Text);
        return allowFailure ? result : result.EnsureSuccess();
    }

    private static async Task<(string Text, bool Truncated)> ReadBoundedAsync(StreamReader reader)
    {
        var builder = new StringBuilder();
        var buffer = new char[8192];
        var truncated = false;
        int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        {
            var keep = Math.Min(count, OutputLimit - builder.Length);
            builder.Append(buffer, 0, keep);
            truncated |= keep != count;
        }
        return (builder.ToString(), truncated);
    }

    private sealed class GitOutputLimitException() : InvalidOperationException("Git output exceeded the 2 MiB display limit. Narrow the operation or use the terminal.") { }

    private sealed record GitResult(int ExitCode, string Output, string Error)
    {
        public string Display => GitDiagnosticSanitizer.Redact((Output + (Output.Length > 0 && Error.Length > 0 ? "\n" : "") + Error).Trim());

        /// <summary>What a command that may not fail throws when it does.</summary>
        public GitResult EnsureSuccess() =>
            ExitCode == 0 ? this : throw new InvalidOperationException(string.IsNullOrWhiteSpace(Display) ? $"Git exited with code {ExitCode}." : Display);
    }

    // ------------------------------------------------------------------ Recover lost work

    async Task<GitRecoverRun> IGitRecoverRunner.RunAsync(string directory, IReadOnlyList<string> arguments, GitRecoverRunOptions options, CancellationToken cancellationToken)
    {
        var result = await RunAsync(directory, arguments, cancellationToken, allowFailure: true, input: options.Input, readOnly: options.ReadOnly,
            noEditor: options.NoEditor, literalPathspecs: !options.StashPathspecs);
        return new(result.ExitCode, result.Output, GitDiagnosticSanitizer.Redact(result.Error));
    }

    // ------------------------------------------------------------------ Changed files

    /// <summary>
    /// The files that differ from the last commit in the repository around <paramref name="workspacePath"/>: staged, unstaged, new and
    /// deleted ones, and both names of a renamed one, as full paths. Null outside a repository, or when Git cannot be run. It only reads.
    /// </summary>
    public async Task<IReadOnlyList<string>?> GetChangedFilesAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        var directory = Directory.Exists(workspacePath) ? workspacePath : Path.GetDirectoryName(workspacePath);
        if (directory is null || !Directory.Exists(directory)) return null;
        GitResult top, status;
        try
        {
            top = await RunAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken, allowFailure: true, readOnly: true);
            if (top.ExitCode != 0) return null;
            var root = Path.GetFullPath(top.Output.TrimEnd('\r', '\n'));
            status = await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken, allowFailure: true, readOnly: true);
            if (status.ExitCode != 0) return null;
            return [.. GitOutput.ParseStatus(status.Output).SelectMany(change => change.OriginalPath is { } original ? [change.Path, original] : new[] { change.Path })
                .Select(path => Path.GetFullPath(Path.Combine(root, path))).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Win32Exception)
        {
            return null;
        } // Git is not installed.
        catch (GitOutputLimitException)
        {
            return null;
        } // More changes than are worth narrowing down.
    }

    // ------------------------------------------------------------------ Worktrees

    public async Task<IReadOnlyList<GitWorktreeInfo>> ListWorktreesAsync(string root, CancellationToken cancellationToken)
    {
        var result = await RunAsync(root, GitWorktreeArguments.List(), cancellationToken, allowFailure: true, readOnly: true);
        // -z arrived in Git 2.36. An older Git refuses the switch; its newline form quotes a reason that needs it, which the parser undoes.
        if (result.ExitCode != 0 && (result.Error.Contains("unknown switch", StringComparison.OrdinalIgnoreCase) || result.Error.Contains("usage:", StringComparison.OrdinalIgnoreCase)))
            result = await RunAsync(root, GitWorktreeArguments.List(nul: false), cancellationToken, allowFailure: true, readOnly: true);
        return GitWorktreeListParser.Parse(result.EnsureSuccess().Output);
    }

    public async Task<int> CountWorktreeChangesAsync(string worktreePath, CancellationToken cancellationToken) =>
        GitWorktreeListParser.CountChanges((await RunAsync(worktreePath, GitWorktreeArguments.Status(), cancellationToken, readOnly: true)).Output);

    public async Task<string> RunWorktreeCommandAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        // Only worktree commands come through here; anything else has its own method with its own checks.
        if (arguments.Count < 2 || arguments[0] != "worktree") throw new ArgumentException("Only git worktree commands can be run here.", nameof(arguments));
        return (await RunAsync(root, arguments, cancellationToken)).Display;
    }
}
