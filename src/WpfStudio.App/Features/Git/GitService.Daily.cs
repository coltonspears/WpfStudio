using System.Text;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// Daily work beyond commit and sync: discard, partial staging, amend, stash, branch and tag management, history actions and
/// comparisons. The commands are built and checked in <see cref="GitWorkflow"/>, <see cref="GitPatch"/> and <see cref="GitDiscardPlan"/>.
/// </summary>
public sealed partial class GitService
{
    private const int StashLimit = 50;

    /// <summary>Branches, tags, stashes and the Pull mode, read beside the rest of a refresh.</summary>
    private static async Task<GitDailyState> LoadDailyAsync(string root, CancellationToken cancellationToken)
    {
        var refsTask = RunAsync(root, ["for-each-ref", "--sort=-committerdate", GitRefList.Format, "refs/heads", "refs/remotes", "refs/tags"], cancellationToken, allowFailure: true, readOnly: true);
        var stashTask = RunAsync(root, ["stash", "list", $"--max-count={StashLimit}", GitStashes.ListFormat, "--name-only", "--diff-merges=first-parent"], cancellationToken,
            allowFailure: true, readOnly: true, literalPathspecs: false);
        var modeTask = RunAsync(root, ["config", "--local", "--get", GitWorkflow.PullModeKey], cancellationToken, allowFailure: true, readOnly: true);
        await Task.WhenAll(refsTask, stashTask, modeTask);
        var refs = await refsTask; var stashes = await stashTask; var mode = await modeTask;
        var stashed = stashes.ExitCode == 0 ? GitStashes.Parse(stashes.Output) : [];
        if (stashed.Where(stash => stash.NewFilesId is not null).Select(stash => stash.NewFilesId!).ToArray() is { Length: > 0 } added)
        {
            var newFiles = await RunAsync(root, ["diff-tree", "--root", "-r", "--name-only", "--stdin"], cancellationToken, allowFailure: true, readOnly: true, input: string.Join('\n', added) + "\n");
            if (newFiles.ExitCode == 0) stashed = GitStashes.WithNewFiles(stashed, newFiles.Output);
        }
        return new(refs.ExitCode == 0 ? GitRefList.Parse(refs.Output) : [], stashed,
            GitWorkflow.ParsePullMode(mode.ExitCode == 0 ? mode.Output : null));
    }

    // ------------------------------------------------------------------ Discard

    public Task<bool> HasCommitsAsync(string root, CancellationToken cancellationToken = default) => HasHeadAsync(root, cancellationToken);

    /// <summary>What <paramref name="plan"/> loses, in words: files and changed lines, and the files that go to <paramref name="recycleTarget"/>.</summary>
    public async Task<string> DescribeDiscardAsync(string root, GitDiscardPlan plan, bool hasHead, string recycleTarget, CancellationToken cancellationToken = default)
    {
        var working = GitRefList.ParseNumstat((await RunAsync(root, ["diff", "--no-ext-diff", "--no-textconv", "--numstat", "-z"], cancellationToken, readOnly: true)).Output);
        var whole = GitRefList.ParseNumstat((await RunAsync(root, ["diff", "--no-ext-diff", "--no-textconv", "--numstat", "-z", hasHead ? "HEAD" : "--cached"], cancellationToken, readOnly: true)).Output);
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in plan.FromIndex) if (working.TryGetValue(path, out var count)) lines[path] = count;
        foreach (var path in plan.FromHead.Concat(plan.RemoveFromIndex)) if (whole.TryGetValue(path, out var count)) lines[path] = count;
        return plan.Describe(lines, recycleTarget);
    }

    /// <summary>
    /// Runs the Git half of a discard: unstage new files, restore files from HEAD or the index. The working files the plan
    /// recycles must already be in the Recycle Bin; these commands never delete a working file.
    /// </summary>
    public async Task<string> DiscardAsync(string root, GitDiscardPlan plan, CancellationToken cancellationToken = default)
    {
        foreach (var path in plan.Paths) ValidatePaths(root, [path]);
        var output = new StringBuilder();
        foreach (var (arguments, paths) in plan.Commands())
            output.AppendLine((await RunAsync(root, arguments, cancellationToken, input: string.Join('\0', paths))).Display);
        return output.ToString().Trim();
    }

    // ------------------------------------------------------------------ Lines

    /// <summary>
    /// Stages (<paramref name="staged"/> and <paramref name="discard"/> false), unstages (<paramref name="staged"/> true) or discards
    /// from the working file (<paramref name="discard"/> true) only the selected lines of <paramref name="change"/>.
    /// </summary>
    public async Task<string> ApplyLinesAsync(string root, GitChange change, PatchSelection selection, bool staged, bool discard, CancellationToken cancellationToken = default)
    {
        ValidatePaths(root, [change.Path]);
        if (change.IsConflict) throw new InvalidOperationException("Resolve the conflict first. Lines of a conflicted file cannot be staged on their own.");
        if (staged && discard) throw new ArgumentException("Staged lines are unstaged, not discarded.", nameof(discard));
        var untracked = change.IndexStatus == '?';
        if (discard && (untracked || (change.IndexStatus == ' ' && change.WorkTreeStatus == 'A')))
            throw new InvalidOperationException("This file is not tracked yet. Discard the whole file instead; it goes to the Recycle Bin.");
        if (discard && await HasConvertedMixedLineEndingsAsync(root, change.Path, cancellationToken))
            throw new InvalidOperationException("This file mixes Windows and Unix line endings, and Git converts line endings here, so discarding lines would rewrite the endings of the whole file. Discard the whole file instead, or make its line endings consistent first.");
        // An untracked file has no diff until Git knows of it: mark it as to be added, which stages no content.
        if (untracked) await RunAsync(root, ["add", "--intent-to-add", "--", change.Path], cancellationToken);
        try
        {
            var patchText = (await RunAsync(root, ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", "--unified=3", .. staged ? new[] { "--cached" } : [], "--", change.Path],
                cancellationToken, readOnly: true, raw: true)).Output;
            var file = GitPatch.Parse(patchText).FirstOrDefault() ?? throw new InvalidOperationException("Git shows no text changes in this file any more. Refresh to see its current state.");
            if (GitPatch.Verify(file, selection) is { } problem) throw new InvalidOperationException(problem);
            // Staging applies the lines to the index as they are; unstaging and discarding take them back out of the side that has them.
            var reverse = staged || discard;
            var patch = GitPatch.Build(file, selection, reverse) ?? throw new InvalidOperationException("Select the changed lines first.");
            string[] arguments = ["apply", "--whitespace=nowarn", .. discard ? Array.Empty<string>() : ["--cached"], .. reverse ? new[] { "-R" } : [], "-"];
            var result = await RunAsync(root, arguments, cancellationToken, input: patch, raw: true, allowFailure: true);
            if (result.ExitCode != 0)
                throw new InvalidOperationException("Git could not apply the selected lines: " + result.Display + " Refresh and select the lines again.");
            untracked = false;
            var count = selection.Count;
            return $"{(discard ? "Discarded" : staged ? "Unstaged" : "Staged")} {count} line{(count == 1 ? "" : "s")} of {change.Path}.";
        }
        finally
        {
            // Nothing was staged: the file goes back to being untracked, as it was.
            if (untracked) await RunAsync(root, ["rm", "--cached", "--quiet", "--force", "--", change.Path], CancellationToken.None, allowFailure: true);
        }
    }

    /// <summary>
    /// True when the working file has both CRLF and lone LF line endings and Git converts line endings for it (core.autocrlf, or a
    /// text or eol attribute). <c>git apply</c> then writes the whole file back through that conversion, changing lines not picked.
    /// </summary>
    private async Task<bool> HasConvertedMixedLineEndingsAsync(string root, string path, CancellationToken cancellationToken)
    {
        // Each entry reads "i/<index> w/<working> attr/<attributes>\t<path>".
        var entry = (await RunAsync(root, ["ls-files", "--eol", "-z", "--", path], cancellationToken, readOnly: true)).Output.Split('\0')[0];
        var fields = entry.Split('\t', 2)[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!fields.Contains("w/mixed", StringComparer.Ordinal)) return false;
        var attributes = fields.FirstOrDefault(field => field.StartsWith("attr/", StringComparison.Ordinal))?["attr/".Length..] ?? "";
        if (attributes.Contains("-text", StringComparison.Ordinal)) return false;
        if (attributes.Contains("text", StringComparison.Ordinal) || attributes.Contains("eol", StringComparison.Ordinal)) return true;
        var autocrlf = (await RunAsync(root, ["config", "--get", "core.autocrlf"], cancellationToken, readOnly: true, allowFailure: true)).Output.Trim();
        return autocrlf.Equals("true", StringComparison.OrdinalIgnoreCase) || autocrlf.Equals("input", StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ Commit options

    /// <summary>The last commit, whether a remote branch already has it, and what it holds relative to its parent; null without commits.</summary>
    public async Task<GitLastCommit?> GetLastCommitAsync(string root, CancellationToken cancellationToken = default)
    {
        var head = await RunAsync(root, ["log", "-1", "--no-show-signature", "--format=%H%x00%P%x00%B"], cancellationToken, allowFailure: true, readOnly: true);
        if (head.ExitCode != 0) return null;
        var fields = head.Output.Split('\0', 3);
        if (fields.Length < 3) return null;
        var id = fields[0].Trim();
        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var pushedTask = GetPushedToAsync(root, id, cancellationToken);
        var files = await GetCommitFilesAsync(root, parents.Length == 0 ? null : parents[0], id, cancellationToken);
        return new(id, fields[2].TrimEnd('\r', '\n'), await pushedTask, parents.Length > 0, files);
    }

    /// <summary>What the commit would hold if amended now: its parent compared with the index (HEAD's changes plus everything staged).</summary>
    public async Task<IReadOnlyList<GitCommitFile>> GetAmendedFilesAsync(string root, GitLastCommit last, CancellationToken cancellationToken = default)
    {
        var parent = last.HasParent ? last.Id + "^" : await EmptyTreeAsync(root, cancellationToken);
        var names = await RunAsync(root, ["diff", "--cached", "-M", "-z", "--no-ext-diff", "--name-status", parent, "--"], cancellationToken, readOnly: true);
        var counts = await RunAsync(root, ["diff", "--cached", "-M", "-z", "--no-ext-diff", "--numstat", parent, "--"], cancellationToken, readOnly: true);
        return GitOutput.ParseCommitFiles(names.Output, counts.Output);
    }

    private static async Task<string> EmptyTreeAsync(string root, CancellationToken cancellationToken) =>
        (await RunAsync(root, ["hash-object", "-t", "tree", "--stdin"], cancellationToken, input: "")).Output.Trim();

    private static async Task<IReadOnlyList<GitCommitFile>> GetCommitFilesAsync(string root, string? parent, string id, CancellationToken cancellationToken)
    {
        string[] range = parent is null ? ["--root", id] : [parent, id];
        var names = await RunAsync(root, ["diff-tree", "-r", "-M", "-z", "--no-commit-id", "--no-ext-diff", "--name-status", .. range, "--"], cancellationToken, readOnly: true);
        var counts = await RunAsync(root, ["diff-tree", "-r", "-M", "-z", "--no-commit-id", "--no-ext-diff", "--numstat", .. range, "--"], cancellationToken, readOnly: true);
        return GitOutput.ParseCommitFiles(names.Output, counts.Output);
    }

    /// <summary>A remote branch that contains <paramref name="commit"/>, preferring the upstream; null when no remote has it.</summary>
    public async Task<string?> GetPushedToAsync(string root, string commit, CancellationToken cancellationToken = default)
    {
        GitWorkflow.RequireCommit(commit);
        var result = await RunAsync(root, ["for-each-ref", "--contains", commit, "--format=%(refname:short)", "refs/remotes"], cancellationToken, allowFailure: true, readOnly: true);
        if (result.ExitCode != 0) return null;
        var names = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(name => !name.EndsWith("/HEAD", StringComparison.Ordinal)).ToList();
        if (names.Count == 0) return null;
        var upstream = await RunAsync(root, ["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], cancellationToken, allowFailure: true, readOnly: true);
        return names.FirstOrDefault(name => name == upstream.Output.Trim()) ?? names[0];
    }

    /// <summary>Commits staged changes, or with <paramref name="amend"/> replaces the last commit with them and this message.</summary>
    public async Task<string> CommitAsync(string root, string message, bool amend, CancellationToken cancellationToken = default)
    {
        if (!amend) return await CommitAsync(root, message, cancellationToken);
        if (string.IsNullOrWhiteSpace(message)) throw new InvalidOperationException("Write a commit message first.");
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken)).Output);
        if (status.Any(x => x.IsConflict)) throw new InvalidOperationException("Resolve all merge conflicts before committing.");
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None) throw new InvalidOperationException("Finish or abort the merge, rebase, cherry-pick or revert before amending.");
        return (await RunAsync(root, ["commit", "--amend", "--file=-"], cancellationToken, input: message)).Display;
    }

    /// <summary>Distinct full messages of the latest commits on HEAD, newest first, to reuse one.</summary>
    public async Task<IReadOnlyList<string>> GetRecentMessagesAsync(string root, int count, CancellationToken cancellationToken = default)
    {
        var log = await RunAsync(root, ["log", $"-{Math.Max(1, count * 2)}", "--no-merges", "--no-show-signature", "--format=%B%x00"], cancellationToken, allowFailure: true, readOnly: true);
        if (log.ExitCode != 0) return [];
        return [.. log.Output.Split('\0').Select(message => message.Trim('\r', '\n', ' ')).Where(message => message.Length > 0).Distinct(StringComparer.Ordinal).Take(count)];
    }

    /// <summary>Moves the branch back one commit and keeps that commit's changes staged. Refused when a remote has the commit.</summary>
    public async Task<(string Output, string Message)> UndoLastCommitAsync(string root, CancellationToken cancellationToken = default)
    {
        var last = await GetLastCommitAsync(root, cancellationToken) ?? throw new InvalidOperationException("There is no commit to undo.");
        if (!last.HasParent) throw new InvalidOperationException("This is the repository's first commit; there is no earlier commit to go back to.");
        if (last.PushedTo is { } remote) throw new InvalidOperationException($"\"{last.Subject}\" is already on {remote}. Undoing it would rewrite published history; revert it instead.");
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None) throw new InvalidOperationException("Finish or abort the operation in progress first.");
        var parent = await RevParseAsync(root, last.Id + "^", cancellationToken) ?? throw new InvalidOperationException("The last commit's parent could not be read.");
        var output = (await RunAsync(root, GitWorkflow.Reset(GitResetMode.Soft, parent), cancellationToken)).Display;
        return (output, last.Message);
    }

    /// <summary>
    /// Folds the staged changes into <paramref name="commit"/>, an earlier commit no remote has: a fixup commit, then a non-interactive
    /// rebase that squashes it in. Unstaged changes are put aside and restored around the rebase. Conflicts stop the rebase for the banner.
    /// </summary>
    public async Task<string> FixupAsync(string root, string commit, CancellationToken cancellationToken = default)
    {
        GitWorkflow.RequireCommit(commit);
        if (await GetPushedToAsync(root, commit, cancellationToken) is { } remote) throw new InvalidOperationException($"That commit is already on {remote}. Folding changes into it would rewrite published history.");
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None) throw new InvalidOperationException("Finish or abort the operation in progress first.");
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken)).Output);
        if (status.Any(x => x.IsConflict)) throw new InvalidOperationException("Resolve the conflicts first.");
        if (!status.Any(x => x.IsStaged)) throw new InvalidOperationException("Stage the changes to fold in first.");
        if ((await RunAsync(root, ["merge-base", "--is-ancestor", commit, "HEAD"], cancellationToken, allowFailure: true)).ExitCode != 0)
            throw new InvalidOperationException("That commit is not on the current branch.");
        // The rebase would drop merge commits after the target, and with them any change made only in the merge itself.
        if ((await RunAsync(root, ["rev-list", "--merges", "--max-count=1", commit + "..HEAD"], cancellationToken, readOnly: true)).Output.Trim().Length > 0)
            throw new InvalidOperationException("A merge commit comes after that commit. Fixing it up would rewrite the merge and could lose changes made in it, so choose a commit after the last merge, or amend in the terminal.");
        // Every commit the rebase rewrites must be local only: rewriting a published one duplicates it under a new ID.
        var rewritten = (await RunAsync(root, ["rev-list", "--count", "HEAD", "--not", commit + "^@"], cancellationToken, readOnly: true)).Output.Trim();
        var local = (await RunAsync(root, ["rev-list", "--count", "HEAD", "--not", commit + "^@", "--remotes"], cancellationToken, readOnly: true)).Output.Trim();
        if (rewritten != local) throw new InvalidOperationException("A commit after that one is already on a remote. Folding changes in would rewrite published history.");
        var isRoot = (await RunAsync(root, ["rev-parse", "--verify", "--quiet", commit + "^"], cancellationToken, allowFailure: true)).ExitCode != 0;
        var (commitArguments, rebaseArguments) = GitWorkflow.Fixup(commit, isRoot);
        var output = new StringBuilder((await RunAsync(root, commitArguments, cancellationToken, noEditor: true)).Display).AppendLine();
        var rebase = await RunAsync(root, rebaseArguments, cancellationToken, allowFailure: true, noEditor: true);
        output.Append(rebase.Display);
        if (rebase.ExitCode != 0)
        {
            if (await GetOperationAsync(root, cancellationToken) == GitOperation.Rebase)
                return output.Append("\nThe rebase stopped for conflicts. Resolve them, then choose Continue, or Abort to keep the fixup commit as it is.").ToString();
            throw new InvalidOperationException(output.ToString().Trim());
        }
        return output.ToString().Trim();
    }

    /// <summary>
    /// Commits on the current branch that no remote has, newest first, as fixup targets: only those after the last merge, since a
    /// fixup rebase cannot keep a merge commit.
    /// </summary>
    public async Task<IReadOnlyList<GitCommit>> GetUnpushedCommitsAsync(string root, int limit, CancellationToken cancellationToken = default)
    {
        var log = await RunAsync(root, ["log", $"-{Math.Max(1, limit)}", "--first-parent", "--no-show-signature", "--decorate=full", HistoryFormat, "HEAD", "--not", "--remotes", "--"],
            cancellationToken, allowFailure: true, readOnly: true);
        return log.ExitCode == 0 ? [.. GitOutput.ParseHistory(log.Output).TakeWhile(commit => commit.ParentCount <= 1)] : [];
    }

    // ------------------------------------------------------------------ Stash

    public async Task<string> StashAsync(string root, string? message, bool includeUntracked, bool keepIndex, CancellationToken cancellationToken = default)
    {
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", includeUntracked ? "--untracked-files=all" : "--untracked-files=no"], cancellationToken)).Output);
        if (status.Count == 0) throw new InvalidOperationException(includeUntracked ? "There are no changes to stash." : "There are no changes to tracked files to stash. Include untracked files to stash new files.");
        if (status.Any(x => x.IsConflict)) throw new InvalidOperationException("Resolve the conflicts first. Git cannot stash a conflicted file.");
        var newest = await RevParseAsync(root, NewestStash, cancellationToken);
        var display = (await RunAsync(root, GitWorkflow.StashPush(message, includeUntracked, keepIndex), cancellationToken, literalPathspecs: false)).Display;
        // Git lists changes inside a submodule but does not stash them, and calls that a success. The newest stash is then an older one.
        if (await RevParseAsync(root, NewestStash, CancellationToken.None) == newest)
            throw new InvalidOperationException("Git stashed nothing: these changes are not in files of this repository. Changes inside a submodule are committed or stashed in the submodule.");
        return display;
    }

    private const string NewestStash = "stash@{0}";

    /// <summary>
    /// Applies a stash (and with <paramref name="pop"/> drops it once it applied cleanly). Conflicts are not an error: the files are
    /// left for the resolver, and a popped stash is kept so nothing is lost.
    /// </summary>
    public Task<string> ApplyStashAsync(string root, GitStash stash, bool pop, CancellationToken cancellationToken = default) =>
        ApplyStashAsync(root, stash, pop, restoreIndex: false, cancellationToken);

    /// <param name="restoreIndex">
    /// Stages again what was staged. A file can differ between the two, and a pop without this loses the staged version with the stash.
    /// </param>
    private static async Task<string> ApplyStashAsync(string root, GitStash stash, bool pop, bool restoreIndex, CancellationToken cancellationToken)
    {
        await RequireStashAsync(root, stash, cancellationToken);
        string[] arguments = ["stash", pop ? "pop" : "apply", .. restoreIndex ? new[] { "--index" } : [], stash.Selector];
        var result = await RunAsync(root, arguments, cancellationToken, allowFailure: true, literalPathspecs: false);
        if (result.ExitCode == 0) return result.Display;
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken)).Output);
        if (status.Any(change => change.IsConflict))
            return result.Display + "\nThe stash conflicts with your files. Resolve each conflicted file in Changes." + (pop ? " The stash was kept; drop it when you are done." : "");
        // Git touches nothing when the staged part does not fit the files any more. All of it then comes back unstaged.
        if (restoreIndex) return await ApplyStashAsync(root, stash, pop, restoreIndex: false, cancellationToken);
        throw new InvalidOperationException(result.Display);
    }

    public async Task<string> DropStashAsync(string root, GitStash stash, CancellationToken cancellationToken = default)
    {
        await RequireStashAsync(root, stash, cancellationToken);
        return (await RunAsync(root, ["stash", "drop", stash.Selector], cancellationToken, literalPathspecs: false)).Display;
    }

    /// <summary>
    /// Runs <paramref name="action"/> (a switch) with the uncommitted changes to tracked files out of the way, then puts them back on top
    /// of where it went. When it fails they go back where they were; when they conflict with the new files the stash is kept.
    /// </summary>
    public async Task<string> CarryChangesAsync(string root, string message, Func<CancellationToken, Task<string>> action, CancellationToken cancellationToken = default)
    {
        await StashAsync(root, message, includeUntracked: false, keepIndex: false, cancellationToken);
        // From here the changes are only in the stash, so putting them back is not something to cancel.
        var id = await RevParseAsync(root, NewestStash, CancellationToken.None) ?? throw GitFilesChanged.Set(new InvalidOperationException($"Your changes were stashed as \"{message}\", but Git could not find that stash again. Look for it in Stashes."));
        var stash = new GitStash(NewestStash, id, "", message, []);
        string output;
        try { output = await action(cancellationToken); }
        catch (Exception exception)
        {
            try { await ApplyStashAsync(root, stash, pop: true, restoreIndex: true, CancellationToken.None); }
            catch (InvalidOperationException restore)
            {
                throw GitFilesChanged.Set(new InvalidOperationException($"{exception.Message}\n\nYour changes are in the stash \"{message}\"; Git could not put them back: {restore.Message}", exception));
            }
            throw;
        }
        try { return output + "\n" + await ApplyStashAsync(root, stash, pop: true, restoreIndex: true, CancellationToken.None); }
        catch (InvalidOperationException exception)
        {
            throw GitFilesChanged.Set(new InvalidOperationException($"The switch worked, but your changes could not be applied on top: {exception.Message}\n\nThey are safe in the stash \"{message}\".", exception));
        }
    }

    /// <summary>Stash numbers shift as stashes come and go: the selector must still name the stash the reader chose.</summary>
    private static async Task RequireStashAsync(string root, GitStash stash, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireStash(stash.Selector);
        if (await RevParseAsync(root, stash.Selector, cancellationToken) != stash.Id)
            throw new InvalidOperationException("The stash list changed since it was shown. Refresh and choose the stash again.");
    }

    // ------------------------------------------------------------------ Sync, branches and tags

    public async Task<string> FetchAsync(string root, bool prune, CancellationToken cancellationToken = default, bool signIn = false) =>
        prune ? (await RunAsync(root, ["fetch", "--prune"], cancellationToken, signIn: signIn)).Display : await FetchAsync(root, cancellationToken, signIn);

    /// <summary>Pulls with the chosen mode. A merge or rebase that stops for conflicts is left for the banner rather than reported as a failure.</summary>
    public async Task<string> PullAsync(string root, GitPullMode mode, CancellationToken cancellationToken = default, bool signIn = false)
    {
        await RequireCleanAsync(root, cancellationToken);
        await RequirePullUnobstructedAsync(root, signIn, cancellationToken);
        var result = await RunAsync(root, GitWorkflow.Pull(mode), cancellationToken, allowFailure: true, signIn: signIn, noEditor: true);
        if (result.ExitCode == 0) return result.Display;
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None)
            return result.Display + "\nResolve the conflicts, then choose Continue. Abort returns the branch to where it was.";
        throw new InvalidOperationException(result.Display);
    }

    public Task SetPullModeAsync(string root, GitPullMode mode, CancellationToken cancellationToken = default) =>
        RunAsync(root, ["config", "--local", GitWorkflow.PullModeKey, GitWorkflow.PullModeValue(mode)], cancellationToken);

    /// <summary>Commits on <paramref name="branch"/> that no other branch, remote branch or tag has, as "abc1234 Subject", newest first.</summary>
    public async Task<IReadOnlyList<string>> GetUniqueCommitsAsync(string root, string branch, CancellationToken cancellationToken = default)
    {
        RequireName(branch);
        // --exclude takes a pattern relative to refs/heads/ for --branches; branch names cannot hold the pattern characters * ? [.
        var log = await RunAsync(root, ["log", "-50", "--no-show-signature", "--format=%h %s", "refs/heads/" + branch, "--not", "--exclude=" + branch, "--branches", "--remotes", "--tags", "--"],
            cancellationToken, readOnly: true);
        return log.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// The remote branches, as last fetched, that are the only other place holding commits of <paramref name="branch"/>: no other
    /// local branch or tag has them. Empty when one does. Such a remote-tracking branch may already be gone on the server.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetRemoteOnlyHoldersAsync(string root, string branch, CancellationToken cancellationToken = default)
    {
        RequireName(branch);
        var newest = (await RunAsync(root, ["rev-list", "--max-count=1", "refs/heads/" + branch, "--not", "--exclude=" + branch, "--branches", "--tags", "--"],
            cancellationToken, readOnly: true)).Output.Trim();
        if (newest.Length == 0) return [];
        var holders = await RunAsync(root, ["for-each-ref", "--format=%(refname:short)", "--contains", newest, "refs/remotes"], cancellationToken, readOnly: true);
        return holders.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>Deletes a local branch. The caller has confirmed what <see cref="GetUniqueCommitsAsync"/> said would be lost.</summary>
    public async Task<string> DeleteBranchAsync(string root, string branch, CancellationToken cancellationToken = default)
    {
        RequireName(branch);
        return (await RunAsync(root, ["branch", "-D", "--", branch], cancellationToken)).Display;
    }

    public async Task<string> RenameBranchAsync(string root, string branch, string newName, CancellationToken cancellationToken = default)
    {
        RequireName(branch);
        await RequireBranchNameAsync(root, newName, cancellationToken);
        return (await RunAsync(root, ["branch", "-m", "--", branch, newName], cancellationToken)).Display;
    }

    /// <summary>Creates a local branch that tracks <paramref name="remoteBranch"/> (such as <c>origin/feature</c>) and switches to it.</summary>
    public async Task<string> CheckoutTrackingAsync(string root, string remoteBranch, string localName, CancellationToken cancellationToken = default)
    {
        RequireName(remoteBranch);
        await RequireBranchNameAsync(root, localName, cancellationToken);
        await RequireTreeUnobstructedAsync(root, "refs/remotes/" + remoteBranch, "Checking out " + remoteBranch, cancellationToken);
        return (await RunAsync(root, ["switch", "--no-guess", "--track", "-c", localName, "refs/remotes/" + remoteBranch], cancellationToken)).Display;
    }

    /// <summary>Sets <paramref name="branch"/>'s upstream to a remote branch, or with null removes it.</summary>
    public async Task<string> SetUpstreamAsync(string root, string branch, string? upstream, CancellationToken cancellationToken = default)
    {
        RequireName(branch);
        if (upstream is null) return (await RunAsync(root, ["branch", "--unset-upstream", "--", branch], cancellationToken)).Display;
        RequireName(upstream);
        return (await RunAsync(root, ["branch", "--set-upstream-to=" + upstream, "--", branch], cancellationToken)).Display;
    }

    /// <summary>Creates a branch at <paramref name="startPoint"/> (a branch, tag or commit) and, when asked, switches to it.</summary>
    public async Task<string> CreateBranchAsync(string root, string name, string startPoint, bool switchTo, CancellationToken cancellationToken = default)
    {
        await RequireBranchNameAsync(root, name, cancellationToken);
        var commit = await RevParseAsync(root, startPoint, cancellationToken) ?? throw new InvalidOperationException($"\"{startPoint}\" is not a branch, tag or commit here.");
        if (switchTo) await RequireTreeUnobstructedAsync(root, commit, "Switching to " + name, cancellationToken);
        // Git refuses by itself, keeping the files, when switching would overwrite a local change.
        return (await RunAsync(root, switchTo ? ["switch", "--no-guess", "-c", name, commit] : ["branch", "--", name, commit], cancellationToken)).Display;
    }

    /// <summary>Creates a tag at <paramref name="commit"/>: annotated with <paramref name="message"/> when one is given, lightweight otherwise.</summary>
    public async Task<string> CreateTagAsync(string root, string name, string commit, string? message, CancellationToken cancellationToken = default)
    {
        if (GitRefNameRules.Problem(name, kind: "tag") is { } problem) throw new InvalidOperationException(problem);
        GitWorkflow.RequireCommit(commit);
        if ((await RunAsync(root, ["check-ref-format", "refs/tags/" + name], cancellationToken, allowFailure: true, readOnly: true)).ExitCode != 0)
            throw new InvalidOperationException($"\"{name}\" is not a valid tag name.");
        return string.IsNullOrWhiteSpace(message)
            ? (await RunAsync(root, ["tag", "--", name, commit], cancellationToken)).Display
            : (await RunAsync(root, ["tag", "--annotate", "--file=-", "--", name, commit], cancellationToken, input: message.Trim())).Display;
    }

    // ------------------------------------------------------------------ History actions

    /// <summary>Applies a commit's change onto the current branch. Conflicts stop for the banner; a merge commit is taken relative to its first parent.</summary>
    public Task<string> CherryPickAsync(string root, string commit, bool isMerge, CancellationToken cancellationToken = default) =>
        PickAsync(root, ["cherry-pick", .. isMerge ? new[] { "-m", "1" } : [], commit], commit, cancellationToken);

    /// <summary>Adds a commit that undoes <paramref name="commit"/>. Conflicts stop for the banner.</summary>
    public Task<string> RevertAsync(string root, string commit, bool isMerge, CancellationToken cancellationToken = default) =>
        PickAsync(root, ["revert", "--no-edit", .. isMerge ? new[] { "-m", "1" } : [], commit], commit, cancellationToken);

    private async Task<string> PickAsync(string root, string[] arguments, string commit, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None) throw new InvalidOperationException("Finish or abort the operation in progress first.");
        await RequireCleanAsync(root, cancellationToken);
        await RequireUnobstructedAsync(root, await ChangedPathsAsync(root, commit, cancellationToken), arguments[0] == "revert" ? "Reverting" : "Cherry-picking", cancellationToken);
        var result = await RunAsync(root, arguments, cancellationToken, allowFailure: true, noEditor: true);
        if (result.ExitCode == 0) return result.Display;
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None)
            return result.Display + "\nResolve the conflicts, then choose Continue. Abort returns the branch to where it was.";
        throw new InvalidOperationException(result.Display);
    }

    /// <summary>What resetting the current branch to <paramref name="commit"/> moves it off, and which files have uncommitted changes.</summary>
    public async Task<GitResetImpact> GetResetImpactAsync(string root, string commit, CancellationToken cancellationToken = default)
    {
        GitWorkflow.RequireCommit(commit);
        var log = await RunAsync(root, ["log", "-50", "--no-show-signature", "--format=%h %s", commit + "..HEAD", "--"], cancellationToken, readOnly: true);
        var status = GitOutput.ParseStatus((await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], cancellationToken)).Output);
        var head = await RevParseAsync(root, "HEAD", cancellationToken);
        // The branch falls behind what was published when a commit it leaves is on a remote.
        var pushed = head is null || head == commit ? null : await GetPushedToAsync(root, head, cancellationToken);
        var overwritten = await GetObstructionsAsync(root, await TreePathsAsync(root, commit, cancellationToken), cancellationToken);
        return new(log.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), [.. status.Select(change => change.Path).Distinct(StringComparer.Ordinal)], pushed, overwritten);
    }

    public async Task<string> ResetAsync(string root, GitResetMode mode, string commit, CancellationToken cancellationToken = default)
    {
        if (await GetOperationAsync(root, cancellationToken) != GitOperation.None) throw new InvalidOperationException("Finish or abort the operation in progress first.");
        // git reset --hard writes over untracked and ignored files the commit tracks, without asking.
        if (mode == GitResetMode.Hard) await RequireTreeUnobstructedAsync(root, commit, "A hard reset", cancellationToken, untrackedToo: true);
        var output = (await RunAsync(root, GitWorkflow.Reset(mode, commit), cancellationToken)).Display;
        return output.Length > 0 ? output : $"The branch now points at {commit[..8]}.";
    }

    /// <summary>Commits matching a history search, newest first, at most <paramref name="limit"/>.</summary>
    public async Task<IReadOnlyList<GitCommit>> SearchHistoryAsync(string root, GitHistorySearchKind kind, string text, int limit, CancellationToken cancellationToken = default)
    {
        var filter = GitWorkflow.HistorySearch(kind, text);
        if (filter.Length == 0) return [];
        if (kind == GitHistorySearchKind.Path) ValidatePaths(root, [filter[^1]]);
        if (kind == GitHistorySearchKind.Lines) ValidatePaths(root, [GitWorkflow.HistoryLines(text)!.Value.Path]);
        var log = await RunAsync(root, ["log", $"-{Math.Max(1, limit)}", "--no-show-signature", "--decorate=full", HistoryFormat, .. filter], cancellationToken, readOnly: true);
        return GitOutput.ParseHistory(log.Output);
    }

    // ------------------------------------------------------------------ Compare with the working tree

    /// <summary>Files that differ between <paramref name="reference"/> and the working tree (staged or not), optionally only <paramref name="path"/>.</summary>
    public async Task<(string Commit, IReadOnlyList<GitCommitFile> Files)> CompareWithWorkingTreeAsync(string root, string reference, string? path, CancellationToken cancellationToken = default)
    {
        var commit = await RevParseAsync(root, reference, cancellationToken) ?? throw new InvalidOperationException($"\"{reference}\" is not a branch, tag or commit here.");
        string[] paths = path is null ? [] : ValidatePaths(root, [path.Replace('\\', '/')]);
        var names = await RunAsync(root, ["diff", "-M", "-z", "--no-ext-diff", "--name-status", commit, "--", .. paths], cancellationToken, readOnly: true);
        var counts = await RunAsync(root, ["diff", "-M", "-z", "--no-ext-diff", "--numstat", commit, "--", .. paths], cancellationToken, readOnly: true);
        return (commit, GitOutput.ParseCommitFiles(names.Output, counts.Output));
    }

    /// <summary>One file at <paramref name="commit"/> beside its working version.</summary>
    public async Task<GitDiff> GetWorkingCompareDiffAsync(string root, string commit, string label, GitCommitFile file, CancellationToken cancellationToken = default)
    {
        GitWorkflow.RequireCommit(commit);
        ValidatePaths(root, file.OriginalPath is null ? [file.Path] : [file.Path, file.OriginalPath]);
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, file.Path));
        string? before = null, after = null, message = null;
        try
        {
            if (file.Status != 'A') before = await ReadBlobAsync(root, $"{commit}:{file.OriginalPath ?? file.Path}", cancellationToken);
            if (file.Status != 'D') { var working = await ReadWorkingFileAsync(path, cancellationToken); after = working.Text; message = working.Message; }
        }
        catch (GitOutputLimitException) { message = TooLargeMessage; }
        if (message is null && (IsBinary(before) || IsBinary(after))) message = BinaryMessage;
        if (message is not null) before = after = null;
        return new($"{label} · {file.Path}", path, "", before, after, label, "Working tree", message);
    }

    /// <summary>The full commit ID a branch, tag, commit or expression names; null when it names none.</summary>
    public static async Task<string?> RevParseAsync(string root, string reference, CancellationToken cancellationToken = default)
    {
        RequireName(reference);
        var result = await RunAsync(root, ["rev-parse", "--verify", "--quiet", "--end-of-options", reference + "^{commit}"], cancellationToken, allowFailure: true, readOnly: true);
        return result.ExitCode == 0 ? result.Output.Trim() : null;
    }

    /// <summary>A name read from Git's own lists, refused before it reaches a command line if it could be taken for an option.</summary>
    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('-') || name.Contains('\0') || name.Contains('\n')) throw new InvalidOperationException("Choose a branch, tag or commit from the list.");
    }

    // ------------------------------------------------------------------ Untracked and ignored files in the way

    /// <summary>Every file <paramref name="commit"/> tracks.</summary>
    private static async Task<IReadOnlyList<string>> TreePathsAsync(string root, string commit, CancellationToken cancellationToken) =>
        (await RunAsync(root, ["ls-tree", "-r", "--name-only", "-z", "--end-of-options", commit], cancellationToken, readOnly: true)).Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// The untracked and ignored files that writing <paramref name="incoming"/> into the working tree would replace or remove: the same
    /// path, a folder where a file comes in, or a file where a folder comes in. Git refuses for an untracked file on its own, but a hard
    /// reset writes over both, and a switch, merge, pull, cherry-pick or revert writes over an ignored file without asking.
    /// </summary>
    /// <param name="ignoredOnly">Only ignored files: for commands where Git itself refuses, with its own message, to write over an untracked one.</param>
    public static async Task<IReadOnlyList<string>> GetObstructionsAsync(string root, IReadOnlyCollection<string> incoming, CancellationToken cancellationToken = default, bool ignoredOnly = false)
    {
        if (incoming.Count == 0) return [];
        string[] list = ignoredOnly ? ["ls-files", "--others", "--ignored", "--exclude-standard", "-z"] : ["ls-files", "--others", "-z"];
        var others = (await RunAsync(root, list, cancellationToken, readOnly: true)).Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (others.Length == 0) return [];
        var files = new HashSet<string>(incoming, StringComparer.Ordinal);
        var folders = new HashSet<string>(incoming.SelectMany(Folders), StringComparer.Ordinal);
        return [.. others.Where(path => files.Contains(path) || folders.Contains(path) || Folders(path).Any(files.Contains)).Order(StringComparer.Ordinal)];
    }

    private static IEnumerable<string> Folders(string path)
    {
        for (var index = path.IndexOf('/', StringComparison.Ordinal); index > 0; index = path.IndexOf('/', index + 1)) yield return path[..index];
    }

    /// <summary>
    /// Refuses <paramref name="action"/> when it would write over ignored files, or, with <paramref name="untrackedToo"/>, untracked
    /// ones as well, naming them. Switch, merge, pull, cherry-pick and revert need only the ignored check: Git refuses for untracked
    /// files itself, with its own message, but silently replaces ignored ones. A hard reset replaces both.
    /// </summary>
    private static async Task RequireUnobstructedAsync(string root, IReadOnlyCollection<string> incoming, string action, CancellationToken cancellationToken, bool untrackedToo = false)
    {
        var obstructions = await GetObstructionsAsync(root, incoming, cancellationToken, ignoredOnly: !untrackedToo);
        if (obstructions.Count == 0) return;
        var names = string.Join("\n", obstructions.Take(8).Select(path => "  • " + path)) + (obstructions.Count > 8 ? $"\n  … and {obstructions.Count - 8} more" : "");
        var kind = untrackedToo ? "Git does not track (untracked or ignored)" : "Git ignores";
        throw new InvalidOperationException($"{action} would write over {(obstructions.Count == 1 ? "a file" : "files")} {kind}:\n{names}\nMove or rename {(obstructions.Count == 1 ? "it" : "them")} first. WpfStudio never replaces them.");
    }

    /// <summary>As <see cref="RequireUnobstructedAsync"/> for taking everything <paramref name="commit"/> tracks.</summary>
    private static async Task RequireTreeUnobstructedAsync(string root, string commit, string action, CancellationToken cancellationToken, bool untrackedToo = false) =>
        await RequireUnobstructedAsync(root, await TreePathsAsync(root, commit, cancellationToken), action, cancellationToken, untrackedToo);

    /// <summary>The files <paramref name="commit"/> changed relative to its first parent (everything, for a root commit).</summary>
    private static async Task<IReadOnlyList<string>> ChangedPathsAsync(string root, string commit, CancellationToken cancellationToken)
    {
        var parent = await RevParseAsync(root, commit + "^", cancellationToken) ?? await EmptyTreeAsync(root, cancellationToken);
        return (await RunAsync(root, ["diff", "--no-ext-diff", "--no-renames", "--name-only", "-z", parent, commit, "--"], cancellationToken, readOnly: true)).Output
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Fetches what a pull would bring in, then refuses when it would write over ignored files (Git refuses for untracked ones). The pull's own fetch
    /// that follows finds nothing new unless the remote moved in between.
    /// </summary>
    private static async Task RequirePullUnobstructedAsync(string root, bool signIn, CancellationToken cancellationToken)
    {
        await RunAsync(root, ["fetch"], cancellationToken, signIn: signIn);
        if (await RevParseAsync(root, "@{upstream}", cancellationToken) is { } upstream)
            await RequireTreeUnobstructedAsync(root, upstream, "Pull", cancellationToken);
    }
}
