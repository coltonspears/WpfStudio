using System.ComponentModel;

namespace WpfStudio.Core.Git;

/// <summary>
/// How the Recover lost work window runs Git. The application passes the Git pane's own runner (no shell, no prompts, credentials
/// redacted, output bounded, the process tree killed on cancel); the tests pass a real Git in a temporary repository.
/// </summary>
public interface IGitRecoverRunner
{
    /// <summary>Runs Git in <paramref name="directory"/> and returns its exit code and output, whatever the exit code.</summary>
    Task<GitRecoverRun> RunAsync(string directory, IReadOnlyList<string> arguments, GitRecoverRunOptions options, CancellationToken cancellationToken);
}

/// <param name="ReadOnly">A read: Git must not take the index lock for it (<c>--no-optional-locks</c>).</param>
/// <param name="Input">Written to Git's standard input, so a thousand commit ids never meet the command line's length limit.</param>
/// <param name="NoEditor">Git keeps its prepared message instead of opening an editor (a cherry-pick of a merge, a revert).</param>
/// <param name="StashPathspecs">A stash command, which needs Git's own pathspec handling instead of literal paths.</param>
public sealed record GitRecoverRunOptions(bool ReadOnly = false, string? Input = null, bool NoEditor = false, bool StashPathspecs = false)
{
    public static GitRecoverRunOptions Read { get; } = new(ReadOnly: true);
    public static GitRecoverRunOptions Write { get; } = new();
}

public sealed record GitRecoverRun(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;
    /// <summary>What Git printed, its output then its errors, for a log or a failure message.</summary>
    public string Message => (Output.Trim() + (Output.Trim().Length > 0 && Error.Trim().Length > 0 ? "\n" : "") + Error.Trim()).Trim();
    public GitRecoverRun EnsureSuccess() => Succeeded ? this : throw new InvalidOperationException(Message.Length > 0 ? Message : $"Git exited with code {ExitCode}.");
}

/// <summary>The repository holding the workspace, or why there is none to read.</summary>
public sealed record GitRecoverRepository(string? Root, string? Message);

/// <summary>
/// A reflog as the window shows it, newest first, with what the actions need to know about the repository now.
/// </summary>
/// <param name="Branch">Whose reflog this is: null for HEAD, else a local branch.</param>
/// <param name="HasMore">The reflog has more entries than were read.</param>
/// <param name="Branches">The local branches, for the history dropdown and the branch name check.</param>
/// <param name="CurrentBranch">The branch HEAD is on; null when HEAD is detached.</param>
/// <param name="Head">The commit HEAD names; null in a repository without commits.</param>
/// <param name="IsClean">No tracked file has staged or unstaged changes.</param>
/// <param name="Operation">"a rebase", "a merge", "a cherry-pick" or "a revert" while one is stopped half way; null when none is.</param>
/// <param name="Undo">The last Git action, when it can be undone.</param>
/// <param name="LostProblem">Why the "not on any branch" marks could not be worked out; null when they were.</param>
public sealed record GitRecoverLog(string Root, string? Branch, IReadOnlyList<GitRecoverEntry> Entries, bool HasMore, IReadOnlyList<string> Branches,
    string? CurrentBranch, string? Head, bool IsClean, string? Operation, GitRecoverUndo? Undo, string? LostProblem = null);

/// <summary>
/// Moving the current branch back to where it was before the last Git action: <paramref name="From"/> is where it is,
/// <paramref name="To"/> where it was.
/// </summary>
public sealed record GitRecoverUndo(GitRecoverAction Action, string Branch, string From, string FromSubject, string To, string ToSubject)
{
    /// <summary>"reset", "amend", "merge", "pull" or "rebase".</summary>
    public string ActionText => Action switch
    {
        GitRecoverAction.Reset => "reset", GitRecoverAction.Amend => "amend", GitRecoverAction.Merge => "merge",
        GitRecoverAction.Pull => "pull", GitRecoverAction.RebaseFinish => "rebase", _ => "action",
    };

    public string Label => "Undo " + ActionText;
    private string Article => Action == GitRecoverAction.Amend ? "an" : "a";
    /// <summary>The Undo bar's sentence.</summary>
    public string BarText => $"The last Git action was {Article} {ActionText} on {Branch}. Undo it to move {Branch} back to {Short(To)} “{ToSubject}”, where it was before.";

    /// <summary>The confirmation: exactly what moves where, and what happens to the files.</summary>
    public string ConfirmText => $"Move {Branch} from {Short(From)} “{FromSubject}” back to {Short(To)} “{ToSubject}”, where it was before the {ActionText}?\n\n"
        + (Action == GitRecoverAction.Amend
            ? "The changes the amend added stay staged, so you can commit them again. The amended commit stays in this list."
            : $"Your working files change to match {Short(To)}. Uncommitted changes are kept; if one is in a file that has to change, Git stops and nothing moves. "
              + $"{Short(From)} stays in this list, so this can be undone too.");

    private static string Short(string id) => id[..Math.Min(7, id.Length)];
}

/// <summary>What moving the current branch to another commit leaves behind, for Reset's confirmations.</summary>
/// <param name="Head">The commit HEAD names now; the reset is refused if it moved meanwhile.</param>
/// <param name="Leaving">Commits on the branch after the target, newest first, as "abc1234 Subject"; at most 50.</param>
/// <param name="ChangedFiles">Tracked files with uncommitted changes, which a hard reset discards.</param>
/// <param name="PushedTo">A remote branch that has the commit the branch leaves; null when none has it.</param>
/// <param name="Overwritten">For a hard reset: untracked or ignored files it would write over.</param>
public sealed record GitRecoverResetImpact(string Head, string? Branch, IReadOnlyList<string> Leaving, IReadOnlyList<string> ChangedFiles, string? PushedTo, IReadOnlyList<string> Overwritten);

/// <summary>What the Recover lost work window asks of Git. The shell tests give the window a fake.</summary>
public interface IGitRecoverService
{
    /// <summary>The repository holding <paramref name="workspacePath"/>, or why there is none.</summary>
    Task<GitRecoverRepository> FindRepositoryAsync(string? workspacePath, CancellationToken cancellationToken);
    /// <summary>The reflog of HEAD (<paramref name="branch"/> null) or of a local branch, at most <paramref name="limit"/> entries, with lost commits marked.</summary>
    Task<GitRecoverLog> LoadAsync(string root, string? branch, int limit, CancellationToken cancellationToken);
    /// <summary>Stash commits that no stash holds any more, newest first. Reads every object of the repository, so it runs only when asked.</summary>
    Task<IReadOnlyList<GitRecoverStash>> FindDroppedStashesAsync(string root, CancellationToken cancellationToken);
    /// <summary>Why <paramref name="name"/> cannot be a new branch, with Git as the judge; null when it can.</summary>
    Task<string?> BranchNameProblemAsync(string root, string name, CancellationToken cancellationToken);
    Task<string> CreateBranchAsync(string root, string name, string commit, CancellationToken cancellationToken);
    /// <summary>Checks out <paramref name="commit"/> with HEAD detached; refused while tracked files have changes.</summary>
    Task<string> CheckoutAsync(string root, string commit, CancellationToken cancellationToken);
    Task<GitRecoverResetImpact> GetResetImpactAsync(string root, string commit, bool hard, CancellationToken cancellationToken);
    /// <summary>Moves the current branch to <paramref name="commit"/>; refused when HEAD is no longer <paramref name="expectedHead"/>.</summary>
    Task<string> ResetAsync(string root, GitResetMode mode, string commit, string expectedHead, CancellationToken cancellationToken);
    /// <summary>Applies <paramref name="commit"/>'s change onto HEAD; a merge is taken relative to its first parent. Conflicts stop for the Git pane.</summary>
    Task<string> CherryPickAsync(string root, string commit, int parentCount, CancellationToken cancellationToken);
    /// <summary><c>git stash apply</c> of a dropped stash's commit. Conflicts are left for the Git pane.</summary>
    Task<string> ApplyStashAsync(string root, string commit, CancellationToken cancellationToken);
    /// <summary>Moves the branch back as <paramref name="undo"/> says; refused when the branch or HEAD moved since it was offered.</summary>
    Task<string> UndoAsync(string root, GitRecoverUndo undo, CancellationToken cancellationToken);
}

/// <summary>
/// The reflog window's Git work: reading a reflog and marking the commits no branch or tag has, finding dropped stashes, and the
/// actions that bring commits back. Every action re-checks the repository before it changes anything, because the list may be
/// minutes old, and refuses to write over a file Git does not track, as the Git pane does.
/// </summary>
public sealed class GitRecoverService(IGitRecoverRunner git) : IGitRecoverService
{
    /// <summary>How many HEAD entries are read for the Undo bar while another history is shown.</summary>
    public const int UndoProbe = 200;
    /// <summary>The most dropped stashes listed.</summary>
    public const int StashLimit = 200;

    private static readonly (string Marker, string Name)[] OperationMarkers =
        [("rebase-merge", "a rebase"), ("rebase-apply", "a rebase"), ("MERGE_HEAD", "a merge"), ("CHERRY_PICK_HEAD", "a cherry-pick"), ("REVERT_HEAD", "a revert")];

    public async Task<GitRecoverRepository> FindRepositoryAsync(string? workspacePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(workspacePath)) return new(null, "Open a solution or project to see what its repository can bring back.");
        var directory = Directory.Exists(workspacePath) ? workspacePath : Path.GetDirectoryName(workspacePath);
        if (directory is null || !Directory.Exists(directory)) return new(null, "The workspace folder is no longer available.");
        GitRecoverRun discovery;
        try
        {
            discovery = await git.RunAsync(directory, ["rev-parse", "--show-toplevel"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception)
        {
            return new(null, "Git was not found. Install Git for Windows, then restart WpfStudio.");
        }
        if (!discovery.Succeeded)
            return discovery.Error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase)
                ? new(null, "This workspace is not in a Git repository, so there is no history to recover.")
                : throw new InvalidOperationException(discovery.Message);
        return new(Path.GetFullPath(discovery.Output.TrimEnd('\r', '\n')), null);
    }

    public async Task<GitRecoverLog> LoadAsync(string root, string? branch, int limit, CancellationToken cancellationToken)
    {
        if (branch is not null) GitRecoverReflog.RequireBranch(branch);
        limit = Math.Max(1, limit);
        // Independent reads start together; none of them writes.
        var headTask = RevParseAsync(root, "HEAD", cancellationToken);
        var currentTask = CurrentBranchAsync(root, cancellationToken);
        var branchesTask = BranchesAsync(root, cancellationToken);
        var cleanTask = IsCleanAsync(root, cancellationToken);
        var operationTask = OperationAsync(root, cancellationToken);
        var logTask = ReadReflogAsync(root, branch, limit + 1, cancellationToken);
        var headLogTask = branch is null ? logTask : ReadReflogAsync(root, null, UndoProbe, cancellationToken);
        await Task.WhenAll(headTask, currentTask, branchesTask, cleanTask, operationTask, logTask, headLogTask).ConfigureAwait(false);

        var head = await headTask.ConfigureAwait(false);
        var current = await currentTask.ConfigureAwait(false);
        var branches = await branchesTask.ConfigureAwait(false);
        var operation = await operationTask.ConfigureAwait(false);
        if (head is null) return new(root, branch, [], false, branches, current, null, true, operation, null);
        var read = await logTask.ConfigureAwait(false);
        var entries = read.Take(limit).ToArray();
        string? lostProblem = null;
        try
        {
            var lost = await LostAsync(root, entries.Select(entry => entry.Id), cancellationToken).ConfigureAwait(false);
            if (lost.Count > 0) entries = [.. entries.Select(entry => lost.Contains(entry.Id) ? entry with { IsLost = true } : entry)];
        }
        catch (InvalidOperationException exception)
        {
            lostProblem = "Could not tell which commits are on no branch: " + exception.Message;
        }
        // The branch's own reflog says where it was before the last action, whichever way that action got there.
        IReadOnlyList<GitRecoverEntry> branchLog = current is null ? [] : current == branch ? read : await ReadReflogAsync(root, current, 2, cancellationToken).ConfigureAwait(false);
        var undo = PlanUndo(await headLogTask.ConfigureAwait(false), branchLog, current, head, operation is not null);
        return new(root, branch, entries, read.Count > limit, branches, current, head, await cleanTask.ConfigureAwait(false), operation, undo, lostProblem);
    }

    /// <summary>
    /// What Undo offers when HEAD's newest entry is a reset, amend, merge, pull or finished rebase on a branch: the branch's position
    /// before it. That is the branch's own previous reflog entry when its newest one is the same action; without a branch reflog it is
    /// HEAD's previous entry, or for a rebase the entry before the rebase started. Nothing when the action left the branch where it was
    /// (a stash's "reset: moving to HEAD"), when HEAD is detached, or while an operation is stopped half way.
    /// </summary>
    public static GitRecoverUndo? PlanUndo(IReadOnlyList<GitRecoverEntry> headLog, IReadOnlyList<GitRecoverEntry> branchLog, string? branch, string? head, bool operationInProgress)
    {
        if (branch is null || operationInProgress || headLog.Count == 0) return null;
        var last = headLog[0];
        if (last.Action is not (GitRecoverAction.Reset or GitRecoverAction.Amend or GitRecoverAction.Merge or GitRecoverAction.Pull or GitRecoverAction.RebaseFinish)) return null;
        if (head is not null && head != last.Id) return null;
        GitRecoverEntry? before = null;
        if (branchLog.Count >= 2 && branchLog[0].Id == last.Id && branchLog[0].Action == last.Action) before = branchLog[1];
        else if (branchLog.Count == 0)
        {
            if (last.Action == GitRecoverAction.RebaseFinish)
            {
                for (var index = 1; index + 1 < headLog.Count && before is null; index++)
                    if (headLog[index].Action == GitRecoverAction.RebaseStart) before = headLog[index + 1];
            }
            else if (headLog.Count >= 2) before = headLog[1];
        }
        return before is null || before.Id == last.Id ? null : new(last.Action, branch, last.Id, last.CommitSubject, before.Id, before.CommitSubject);
    }

    public async Task<IReadOnlyList<GitRecoverStash>> FindDroppedStashesAsync(string root, CancellationToken cancellationToken)
    {
        // A dropped, popped or cleared stash is a commit nothing refers to any more: fsck calls it dangling. The reflogs stay roots
        // (no --no-reflogs), so the stashes still listed, which only the stash's reflog holds, and the commits HEAD's reflog holds,
        // which the list already shows, are not reported. --connectivity-only skips reading every file's content, the slow part.
        var fsck = await git.RunAsync(root, ["fsck", "--no-progress", "--connectivity-only"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        var dangling = GitRecoverReflog.ParseDanglingCommits(fsck.Output);
        // fsck exits non-zero when it finds damage, which does not make what it listed wrong.
        if (dangling.Count == 0) return fsck.Succeeded || fsck.Output.Trim().Length > 0 ? [] : throw new InvalidOperationException(fsck.Message);
        var log = await git.RunAsync(root, ["log", "--no-walk=unsorted", "--no-show-signature", "--stdin", GitRecoverReflog.StashFormat],
            GitRecoverRunOptions.Read with { Input = string.Join('\n', dangling) + "\n" }, cancellationToken).ConfigureAwait(false);
        return [.. GitRecoverReflog.ParseStashes(log.EnsureSuccess().Output).Take(StashLimit)];
    }

    public async Task<string?> BranchNameProblemAsync(string root, string name, CancellationToken cancellationToken)
    {
        name = name.Trim();
        if (QuickBranchProblem(name, await BranchesAsync(root, cancellationToken).ConfigureAwait(false)) is { } problem) return problem;
        var check = await git.RunAsync(root, ["check-ref-format", "--branch", name], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return check.Succeeded ? null : $"Git does not accept \"{name}\" as a branch name.";
    }

    /// <summary>
    /// What is wrong with a new branch name, as it is typed, without asking Git: empty, taken, or against Git's rules, in words.
    /// <see cref="BranchNameProblemAsync"/> asks Git too before a branch is created.
    /// </summary>
    public static string? QuickBranchProblem(string name, IEnumerable<string> branches)
    {
        name = name.Trim();
        if (name.Length == 0) return "Enter a name for the branch.";
        var existing = branches as IReadOnlyCollection<string> ?? [.. branches];
        if (existing.Contains(name, StringComparer.Ordinal)) return $"A branch named {name} already exists. Choose another name.";
        return GitBranchNames.Problem(name, existing);
    }

    public async Task<string> CreateBranchAsync(string root, string name, string commit, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        name = name.Trim();
        if (await BranchNameProblemAsync(root, name, cancellationToken).ConfigureAwait(false) is { } problem) throw new InvalidOperationException(problem);
        (await git.RunAsync(root, ["branch", "--no-track", "--", name, commit], GitRecoverRunOptions.Write, cancellationToken).ConfigureAwait(false)).EnsureSuccess();
        return $"Created the branch {name} at {commit[..7]}.";
    }

    public async Task<string> CheckoutAsync(string root, string commit, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        await RequireNoOperationAsync(root, cancellationToken).ConfigureAwait(false);
        if (!await IsCleanAsync(root, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("Commit or stash your changes first: checking out another commit replaces your working files.");
        var head = await RevParseAsync(root, "HEAD", cancellationToken).ConfigureAwait(false);
        if (head == commit && await CurrentBranchAsync(root, cancellationToken).ConfigureAwait(false) is null) throw new InvalidOperationException("HEAD is already at this commit.");
        // Git refuses by itself to write over an untracked file, but writes over an ignored one without a word.
        if (head is not null) await RequireUnobstructedAsync(root, await ChangedPathsAsync(root, head, commit, cancellationToken).ConfigureAwait(false), "Checking out " + commit[..7], ignoredOnly: true, cancellationToken).ConfigureAwait(false);
        var result = (await git.RunAsync(root, ["switch", "--detach", commit], GitRecoverRunOptions.Write, cancellationToken).ConfigureAwait(false)).EnsureSuccess();
        return result.Message.Length > 0 ? result.Message : $"HEAD is now at {commit[..7]}, detached from any branch.";
    }

    public async Task<GitRecoverResetImpact> GetResetImpactAsync(string root, string commit, bool hard, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        var head = await RevParseAsync(root, "HEAD", cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("This repository has no commits yet.");
        var branch = await CurrentBranchAsync(root, cancellationToken).ConfigureAwait(false);
        var log = await git.RunAsync(root, ["log", "-50", "--no-show-signature", "--format=%h %s", commit + "..HEAD", "--"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        var changed = await ChangedFilesAsync(root, cancellationToken).ConfigureAwait(false);
        string? pushed = null;
        if (head != commit)
        {
            var holders = await git.RunAsync(root, ["for-each-ref", "--count=1", "--format=%(refname:short)", "--contains", head, "refs/remotes"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
            pushed = holders.Succeeded && holders.Output.Trim() is { Length: > 0 } holder ? holder : null;
        }
        var overwritten = hard ? await ObstructionsAsync(root, await HardResetPathsAsync(root, commit, cancellationToken).ConfigureAwait(false), ignoredOnly: false, cancellationToken).ConfigureAwait(false) : [];
        return new(head, branch, log.EnsureSuccess().Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), changed, pushed, overwritten);
    }

    public async Task<string> ResetAsync(string root, GitResetMode mode, string commit, string expectedHead, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        await RequireNoOperationAsync(root, cancellationToken).ConfigureAwait(false);
        var branch = await CurrentBranchAsync(root, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("HEAD is detached, so there is no branch to move. Create a branch at this entry instead.");
        if (await RevParseAsync(root, "HEAD", cancellationToken).ConfigureAwait(false) != expectedHead) throw Changed();
        // git reset --hard writes over untracked and ignored files the commit tracks, without asking.
        if (mode == GitResetMode.Hard)
            await RequireUnobstructedAsync(root, await HardResetPathsAsync(root, commit, cancellationToken).ConfigureAwait(false), "A hard reset", ignoredOnly: false, cancellationToken).ConfigureAwait(false);
        (await git.RunAsync(root, GitWorkflow.Reset(mode, commit), GitRecoverRunOptions.Write, cancellationToken).ConfigureAwait(false)).EnsureSuccess();
        return $"{branch} now points at {commit[..7]}.";
    }

    public async Task<string> CherryPickAsync(string root, string commit, int parentCount, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        await RequireNoOperationAsync(root, cancellationToken).ConfigureAwait(false);
        if (!await IsCleanAsync(root, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("Commit or stash your changes first: Git cherry-picks onto a working tree without changes.");
        // Picking a commit the branch already has leaves an empty pick stopped half way; say so instead.
        var ancestor = await git.RunAsync(root, ["merge-base", "--is-ancestor", commit, "HEAD"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        if (ancestor.ExitCode == 0) throw new InvalidOperationException("The current branch already has this commit, so there is nothing to pick.");
        await RequireUnobstructedAsync(root, await CommitPathsAsync(root, commit, cancellationToken).ConfigureAwait(false), "Cherry-picking " + commit[..7], ignoredOnly: true, cancellationToken).ConfigureAwait(false);
        string[] arguments = parentCount > 1 ? ["cherry-pick", "-m", "1", commit] : ["cherry-pick", commit];
        var result = await git.RunAsync(root, arguments, GitRecoverRunOptions.Write with { NoEditor = true }, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded) return result.Message;
        if (await OperationAsync(root, cancellationToken).ConfigureAwait(false) is not null)
            return result.Message + "\nResolve the conflicts in the Git pane, then choose Continue there. Abort returns the branch to where it was.";
        throw new InvalidOperationException(result.Message);
    }

    public async Task<string> ApplyStashAsync(string root, string commit, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(commit);
        await RequireNoOperationAsync(root, cancellationToken).ConfigureAwait(false);
        var shape = await git.RunAsync(root, ["log", "-1", "--no-show-signature", "--format=%P%x00%s", commit, "--"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        var fields = shape.EnsureSuccess().Output.Split('\0');
        if (fields.Length < 2 || fields[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is not (2 or 3) || !GitRecoverReflog.IsStashSubject(fields[1].Trim()))
            throw new InvalidOperationException("This commit is not shaped like a stash, so Git cannot apply it as one. Cherry-pick it or create a branch at it instead.");
        var result = await git.RunAsync(root, ["stash", "apply", commit], GitRecoverRunOptions.Write with { StashPathspecs = true }, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded) return result.Message.Length > 0 ? result.Message : $"Applied the stash {commit[..7]}.";
        var status = await git.RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        if (status.Succeeded && GitOutput.ParseStatus(status.Output).Any(change => change.IsConflict))
            return result.Message + "\nThe stash conflicts with your files. Resolve each conflicted file in the Git pane's Changes tab.";
        throw new InvalidOperationException(result.Message);
    }

    public async Task<string> UndoAsync(string root, GitRecoverUndo undo, CancellationToken cancellationToken)
    {
        GitWorkflow.RequireCommit(undo.To);
        await RequireNoOperationAsync(root, cancellationToken).ConfigureAwait(false);
        if (await CurrentBranchAsync(root, cancellationToken).ConfigureAwait(false) != undo.Branch || await RevParseAsync(root, "HEAD", cancellationToken).ConfigureAwait(false) != undo.From)
            throw Changed();
        string mode;
        // An amend took the staged changes into the commit: soft gives them back staged, as they were just before it.
        if (undo.Action == GitRecoverAction.Amend) mode = "--soft";
        // A soft or mixed reset left the working files as they were: they already match, so only the branch and the index move.
        else if ((await git.RunAsync(root, ["diff", "--quiet", "--no-ext-diff", undo.To, "--"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false)).ExitCode == 0) mode = "--mixed";
        else
        {
            // --keep moves the files that differ and keeps every other local change; Git stops when a changed or untracked file is in
            // the way, but writes over an ignored one, which is refused here first.
            await RequireUnobstructedAsync(root, await ChangedPathsAsync(root, undo.From, undo.To, cancellationToken).ConfigureAwait(false), $"Undoing the {undo.ActionText}", ignoredOnly: true, cancellationToken).ConfigureAwait(false);
            mode = "--keep";
        }
        var result = await git.RunAsync(root, ["reset", mode, "--quiet", undo.To, "--"], GitRecoverRunOptions.Write, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded) throw new InvalidOperationException(result.Message + "\nNothing moved. Move, commit or stash what is in the way, then undo again.");
        return $"{undo.Branch} is back at {undo.To[..7]}, where it was before the {undo.ActionText}.";
    }

    // ------------------------------------------------------------------ Reads

    private async Task<IReadOnlyList<GitRecoverEntry>> ReadReflogAsync(string root, string? branch, int count, CancellationToken cancellationToken)
    {
        var result = await git.RunAsync(root, GitRecoverReflog.Arguments(branch, count), GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        // HEAD of a repository without commits, or a branch deleted since the list was read, has nothing to show.
        if (!result.Succeeded && (result.Error.Contains("bad revision", StringComparison.OrdinalIgnoreCase) || result.Error.Contains("does not have any commits", StringComparison.OrdinalIgnoreCase))) return [];
        return GitRecoverReflog.Parse(result.EnsureSuccess().Output, branch ?? "HEAD");
    }

    /// <summary>
    /// The commits among <paramref name="ids"/> that no local branch, remote branch or tag reaches, in one <c>git rev-list</c>: the ids
    /// go in on standard input (a reflog of 1,000 entries would pass the command line's length limit on Windows), and the refs on the
    /// command line after <c>--not</c>, which Git documents never applies to what it reads from standard input. One walk is fast
    /// enough for 1,000 entries because Git paints both sides at once and stops as soon as every commit left to visit is reachable from
    /// a ref: it visits the lost commits and the stretch of history between the entries and the branch tips, not the whole history,
    /// and never starts one process per entry as <c>git branch --contains</c> would. <c>--ignore-missing</c> skips a commit Git has
    /// already deleted. Every commit it prints is lost, so only the entries among them are kept.
    /// </summary>
    private async Task<HashSet<string>> LostAsync(string root, IEnumerable<string> ids, CancellationToken cancellationToken)
    {
        var unique = ids.Distinct(StringComparer.Ordinal).ToArray();
        if (unique.Length == 0) return [];
        var result = await git.RunAsync(root, ["rev-list", "--ignore-missing", "--stdin", "--not", "--branches", "--tags", "--remotes"],
            GitRecoverRunOptions.Read with { Input = string.Join('\n', unique) + "\n" }, cancellationToken).ConfigureAwait(false);
        var unreachable = new HashSet<string>(result.EnsureSuccess().Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);
        return [.. unique.Where(unreachable.Contains)];
    }

    private async Task<string?> RevParseAsync(string root, string reference, CancellationToken cancellationToken)
    {
        var result = await git.RunAsync(root, ["rev-parse", "--verify", "--quiet", "--end-of-options", reference + "^{commit}"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return result.Succeeded && result.Output.Trim() is { Length: > 0 } id ? id : null;
    }

    private async Task<string?> CurrentBranchAsync(string root, CancellationToken cancellationToken)
    {
        var result = await git.RunAsync(root, ["symbolic-ref", "--quiet", "HEAD"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        var name = result.Output.Trim();
        return result.Succeeded && name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name["refs/heads/".Length..] : null;
    }

    private async Task<IReadOnlyList<string>> BranchesAsync(string root, CancellationToken cancellationToken)
    {
        var result = await git.RunAsync(root, ["for-each-ref", "--format=%(refname)", "refs/heads/"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return [.. result.EnsureSuccess().Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => name.StartsWith("refs/heads/", StringComparison.Ordinal)).Select(name => name["refs/heads/".Length..])];
    }

    private async Task<IReadOnlyList<string>> ChangedFilesAsync(string root, CancellationToken cancellationToken)
    {
        var status = await git.RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=no"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return [.. GitOutput.ParseStatus(status.EnsureSuccess().Output).Select(change => change.Path).Distinct(StringComparer.Ordinal)];
    }

    private async Task<bool> IsCleanAsync(string root, CancellationToken cancellationToken) => (await ChangedFilesAsync(root, cancellationToken).ConfigureAwait(false)).Count == 0;

    /// <summary>The merge, rebase, cherry-pick or revert stopped half way, in words; null when none is.</summary>
    private async Task<string?> OperationAsync(string root, CancellationToken cancellationToken)
    {
        var result = await git.RunAsync(root, ["rev-parse", .. OperationMarkers.SelectMany(marker => new[] { "--git-path", marker.Marker })], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded) return null;
        foreach (var (path, (_, name)) in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Zip(OperationMarkers))
        {
            var full = Path.GetFullPath(Path.Combine(root, path));
            if (File.Exists(full) || Directory.Exists(full)) return name;
        }
        return null;
    }

    private async Task RequireNoOperationAsync(string root, CancellationToken cancellationToken)
    {
        if (await OperationAsync(root, cancellationToken).ConfigureAwait(false) is { } operation)
            throw new InvalidOperationException($"Finish or abort {operation} in the Git pane first.");
    }

    private async Task<IReadOnlyList<string>> ChangedPathsAsync(string root, string from, string to, CancellationToken cancellationToken)
    {
        var diff = await git.RunAsync(root, ["diff", "--no-ext-diff", "--no-renames", "--name-only", "-z", from, to, "--"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return diff.EnsureSuccess().Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The paths a hard reset to <paramref name="commit"/> writes from the commit: those where the index differs from it.</summary>
    private async Task<IReadOnlyList<string>> HardResetPathsAsync(string root, string commit, CancellationToken cancellationToken)
    {
        var diff = await git.RunAsync(root, ["diff", "--cached", "--no-ext-diff", "--no-renames", "--name-only", "-z", commit, "--"], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return diff.EnsureSuccess().Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The files <paramref name="commit"/> changed relative to its first parent (everything, for a root commit).</summary>
    private async Task<IReadOnlyList<string>> CommitPathsAsync(string root, string commit, CancellationToken cancellationToken)
    {
        if (await RevParseAsync(root, commit + "^1", cancellationToken).ConfigureAwait(false) is { } parent) return await ChangedPathsAsync(root, parent, commit, cancellationToken).ConfigureAwait(false);
        var tree = await git.RunAsync(root, ["diff-tree", "--root", "-r", "--no-commit-id", "--name-only", "-z", commit], GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return tree.EnsureSuccess().Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Untracked (and ignored) files, or with <paramref name="ignoredOnly"/> ignored files only, that writing <paramref name="incoming"/> would replace.</summary>
    private async Task<IReadOnlyList<string>> ObstructionsAsync(string root, IReadOnlyCollection<string> incoming, bool ignoredOnly, CancellationToken cancellationToken)
    {
        if (incoming.Count == 0) return [];
        string[] list = ignoredOnly ? ["ls-files", "--others", "--ignored", "--exclude-standard", "-z"] : ["ls-files", "--others", "-z"];
        var others = await git.RunAsync(root, list, GitRecoverRunOptions.Read, cancellationToken).ConfigureAwait(false);
        return Obstructions(incoming, others.EnsureSuccess().Output.Split('\0', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// The paths in <paramref name="others"/> (files Git does not track) that writing <paramref name="incoming"/> would replace or remove:
    /// the same path, a folder where a file comes in, or a file where a folder comes in.
    /// </summary>
    public static IReadOnlyList<string> Obstructions(IReadOnlyCollection<string> incoming, IReadOnlyCollection<string> others)
    {
        if (incoming.Count == 0 || others.Count == 0) return [];
        var files = new HashSet<string>(incoming, StringComparer.Ordinal);
        var folders = new HashSet<string>(incoming.SelectMany(Folders), StringComparer.Ordinal);
        return [.. others.Where(path => files.Contains(path) || folders.Contains(path) || Folders(path).Any(files.Contains)).Order(StringComparer.Ordinal)];
    }

    private static IEnumerable<string> Folders(string path)
    {
        for (var index = path.IndexOf('/', StringComparison.Ordinal); index > 0; index = path.IndexOf('/', index + 1)) yield return path[..index];
    }

    private async Task RequireUnobstructedAsync(string root, IReadOnlyCollection<string> incoming, string action, bool ignoredOnly, CancellationToken cancellationToken)
    {
        var obstructions = await ObstructionsAsync(root, incoming, ignoredOnly, cancellationToken).ConfigureAwait(false);
        if (obstructions.Count == 0) return;
        var names = string.Join("\n", obstructions.Take(8).Select(path => "  • " + path)) + (obstructions.Count > 8 ? $"\n  … and {obstructions.Count - 8} more" : "");
        var kind = ignoredOnly ? "Git ignores" : "Git does not track (untracked or ignored)";
        throw new InvalidOperationException($"{action} would write over {(obstructions.Count == 1 ? "a file" : "files")} {kind}:\n{names}\nMove or rename {(obstructions.Count == 1 ? "it" : "them")} first. WpfStudio never replaces them.");
    }

    private static InvalidOperationException Changed() => new("The repository changed since this window read it. Nothing was changed; check the list again and retry.");
}
