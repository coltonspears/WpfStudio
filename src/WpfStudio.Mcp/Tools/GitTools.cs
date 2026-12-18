using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>A changed file. The statuses are Git's porcelain letters: M, A, D, R, C, U, ? or a space for none.</summary>
public sealed record StudioGitChange(string Path, string? OriginalPath, char IndexStatus, char WorkTreeStatus);

/// <param name="Operation">A merge, rebase, cherry-pick or revert in progress, in words; null when none is.</param>
public sealed record StudioGitStatus(string Root, string? Branch, string? Upstream, int Ahead, int Behind, string? Operation, IReadOnlyList<StudioGitChange> Changes);

/// <param name="Patch">The unified diff; for an untracked file, its text.</param>
/// <param name="Message">Why there is no patch, such as for a binary file.</param>
public sealed record StudioGitDiff(string Path, string? Patch, string? Message);

public sealed record StudioGitCommit(string Id, string Author, DateTimeOffset Date, string Subject, string? Refs, int Parents);

/// <summary>The Git repository of the open workspace, read only. Every member may be called from any thread.</summary>
public interface IGitHost
{
    /// <summary>The repository's state; null when the workspace is not in a Git repository.</summary>
    /// <exception cref="InvalidOperationException">No workspace is open, or Git could not be run; the message says why.</exception>
    Task<StudioGitStatus?> GetStatusAsync(CancellationToken cancellationToken);
    /// <summary>The diff of a changed file, of what is staged or of what is not.</summary>
    Task<StudioGitDiff> GetDiffAsync(StudioGitChange change, bool staged, CancellationToken cancellationToken);
    /// <summary>Commits of the current branch, newest first.</summary>
    Task<IReadOnlyList<StudioGitCommit>> GetLogAsync(int skip, int count, CancellationToken cancellationToken);
}

/// <param name="Staged">What is staged: modified, added, deleted, renamed, copied; null when nothing is.</param>
/// <param name="Unstaged">What is not staged: modified, deleted, untracked, conflict; null when nothing is.</param>
public sealed record GitChangeRow(string Path, string? Staged = null, string? Unstaged = null, string? From = null);

/// <param name="Total">Changed files, of which <paramref name="Changes"/> is one page.</param>
public sealed record GitStatusResult(string Root, int Ahead, int Behind, int Total, IReadOnlyList<GitChangeRow> Changes, string? Branch = null, string? Upstream = null, string? Operation = null, int? NextOffset = null, string? Note = null);

/// <param name="Truncated">The patch was cut to fit; its first lines are kept.</param>
public sealed record GitFileDiff(string Path, string? Patch = null, bool Truncated = false, string? Note = null);

/// <param name="Left">Changed files not shown because the character budget ran out; ask for them by path.</param>
public sealed record GitDiffResult(bool Staged, IReadOnlyList<GitFileDiff> Files, IReadOnlyList<string>? Left = null, string? Note = null);

public sealed record GitCommitRow(string Id, string Author, string Date, string Subject, string? Refs = null, bool? Merge = null);

public sealed record GitLogResult(IReadOnlyList<GitCommitRow> Commits, int? NextOffset = null, string? Note = null);

/// <summary>Reading the Git repository of the open workspace: what changed, the diffs and the history. Nothing here changes the repository.</summary>
public sealed class GitToolProvider(IGitHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "git";
    public string Title => "Git";
    public string Summary => "Read the Git repository of the open workspace: the changed files, their diffs, staged or not, and the history of the current branch. Read only.";
    public string? Instructions => null;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new GitTools(host, studio));
}

internal sealed class GitTools(IGitHost host, IStudioHost studio)
{
    internal const int MostDiffCharacters = 200_000;

    [McpServerTool(Name = "git_status", Title = "Git status", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads the Git repository of the open workspace as the IDE's Git pane does: the branch, its upstream and how far ahead and behind it is, a merge or rebase in progress, and each changed file with what is staged and what is not (modified, added, deleted, renamed, untracked, conflict). Paths are relative to the repository root. Read only.")]
    public async Task<GitStatusResult> Status(
        [Description("Skip this many changed files; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many changed files, 1 to 1000.")] int limit = 200,
        CancellationToken cancellationToken = default)
    {
        var status = await RequireAsync(cancellationToken).ConfigureAwait(false);
        var (page, next) = ToolInput.Page(status.Changes, offset, limit, 1000);
        return new(status.Root, status.Ahead, status.Behind, status.Changes.Count,
            [.. page.Select(c => new GitChangeRow(c.Path, Staged(c), Unstaged(c), c.OriginalPath))], status.Branch, status.Upstream, status.Operation, next,
            status.Changes.Count == 0 ? "The working tree is clean." : null);
    }

    [McpServerTool(Name = "git_diff", Title = "Git diff", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns unified diffs of the changed files of the Git repository: what is not staged (the working tree against the index) or, with staged true, what is staged (the index against HEAD). An untracked file shows its text. With path, only that file; without, every changed file in git_status order until about 200,000 characters, and left names the files that did not fit. Each patch is cut at maxChars. Read only.")]
    public async Task<GitDiffResult> Diff(
        [Description("A changed file: relative to the repository root, relative to the workspace folder, or full. Omit for every changed file.")] string? path = null,
        [Description("Diff what is staged instead of what is not.")] bool staged = false,
        [Description("At most this many characters of each file's patch, 1,000 to 100,000.")] int maxChars = 20_000,
        CancellationToken cancellationToken = default)
    {
        var status = await RequireAsync(cancellationToken).ConfigureAwait(false);
        maxChars = Math.Clamp(maxChars, 1_000, 100_000);
        IReadOnlyList<StudioGitChange> changes;
        if (string.IsNullOrWhiteSpace(path))
            changes = [.. status.Changes.Where(c => staged ? Staged(c) is not null : Unstaged(c) is not null)];
        else
        {
            var change = await FindAsync(status, path, cancellationToken).ConfigureAwait(false);
            if ((staged ? Staged(change) : Unstaged(change)) is null)
                return new(staged, [], null, staged ? $"{change.Path} has nothing staged; its changes are in the working tree (staged false)." : $"{change.Path} has no unstaged changes; its changes are staged (staged true).");
            changes = [change];
        }
        var files = new List<GitFileDiff>();
        int budget = MostDiffCharacters, index = 0;
        // A remainder too small to show a hunk is left for a call by path.
        for (; index < changes.Count && budget >= 1_000; index++)
        {
            var diff = await host.GetDiffAsync(changes[index], staged, cancellationToken).ConfigureAwait(false);
            var (patch, truncated) = Cut(diff.Patch, Math.Min(maxChars, budget));
            budget -= patch?.Length ?? 0;
            files.Add(new(diff.Path, patch, truncated, diff.Message));
        }
        var left = changes.Skip(index).Select(c => c.Path).Take(500).ToArray();
        string? note = changes.Count == 0 ? (staged ? "Nothing is staged." : "Nothing is changed in the working tree" + (status.Changes.Count > 0 ? "; the changes are staged (staged true)." : "."))
            : left.Length > 0 ? $"{changes.Count - index} more changed files did not fit; ask for them by path." : null;
        return new(staged, files, left.Length == 0 ? null : left, note);
    }

    [McpServerTool(Name = "git_log", Title = "Git log", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists commits of the current branch of the workspace's Git repository, newest first: short id, author, date, subject and the branches or tags that point at it. Read only.")]
    public async Task<GitLogResult> Log(
        [Description("Skip this many commits; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many commits, 1 to 200.")] int limit = 30,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0) throw new McpException("offset starts at 0.");
        await RequireAsync(cancellationToken).ConfigureAwait(false);
        limit = Math.Clamp(limit, 1, 200);
        // One more than asked tells whether there is a next page.
        var commits = await host.GetLogAsync(offset, limit + 1, cancellationToken).ConfigureAwait(false);
        var rows = commits.Take(limit).Select(c => new GitCommitRow(c.Id, c.Author, ToolInput.Time(c.Date), ToolInput.Clip(c.Subject, 300) ?? "",
            string.IsNullOrWhiteSpace(c.Refs) ? null : c.Refs, c.Parents > 1 ? true : null)).ToArray();
        return new(rows, commits.Count > limit ? offset + limit : null, rows.Length == 0 ? (offset == 0 ? "The branch has no commits yet." : "No more commits.") : null);
    }

    private async Task<StudioGitStatus> RequireAsync(CancellationToken cancellationToken)
    {
        var workspace = await studio.GetWorkspaceAsync(cancellationToken).ConfigureAwait(false);
        if (workspace.Path is null) throw new McpException(ToolInput.NoWorkspace);
        return await host.GetStatusAsync(cancellationToken).ConfigureAwait(false) ?? throw new McpException("The open workspace is not in a Git repository.");
    }

    /// <summary>The change a path names. Only changed files are diffed: an agent asking for any other file reads it with its own tools.</summary>
    private async Task<StudioGitChange> FindAsync(StudioGitStatus status, string path, CancellationToken cancellationToken)
    {
        string wanted = path.Trim().Replace('\\', '/');
        var byRelative = status.Changes.FirstOrDefault(c => string.Equals(c.Path, wanted, StringComparison.OrdinalIgnoreCase));
        if (byRelative is not null) return byRelative;
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        return status.Changes.FirstOrDefault(c => ToolInput.SamePath(Path.GetFullPath(Path.Combine(status.Root, c.Path)), full))
            ?? throw new McpException($"{path} has no changes in Git. git_status lists the changed files.");
    }

    /// <summary>At most <paramref name="most"/> characters of a patch, cut at a line end so no hunk line is half there.</summary>
    internal static (string? Patch, bool Truncated) Cut(string? patch, int most)
    {
        if (patch is null || patch.Length <= most) return (patch, false);
        int end = patch.LastIndexOf('\n', most - 1);
        var cut = new StringBuilder(patch, 0, end > 0 ? end + 1 : most, most + 80);
        cut.Append(FormattableString.Invariant($"… ({patch.Length - cut.Length:N0} more characters)"));
        return (cut.ToString(), true);
    }

    /// <summary>A conflict has nothing staged yet: both letters then describe the two sides, not the index.</summary>
    private static string? Staged(StudioGitChange change) => IsConflict(change) ? null : change.IndexStatus switch
    {
        'M' or 'T' => "modified", 'A' => "added", 'D' => "deleted", 'R' => "renamed", 'C' => "copied",
        _ => null,
    };

    private static string? Unstaged(StudioGitChange change) =>
        IsConflict(change) ? "conflict"
        : change.WorkTreeStatus switch { 'M' or 'T' => "modified", 'D' => "deleted", '?' => "untracked", 'A' => "added", _ => null };

    private static bool IsConflict(StudioGitChange change) =>
        change.IndexStatus == 'U' || change.WorkTreeStatus == 'U' || (change.IndexStatus == 'A' && change.WorkTreeStatus == 'A') || (change.IndexStatus == 'D' && change.WorkTreeStatus == 'D');
}
