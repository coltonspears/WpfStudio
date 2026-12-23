using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// A branch in the status bar's list: a local one, or a remote one that has no local branch of its name yet. Git lets one worktree at a
/// time have a branch, so a branch another worktree has is opened there rather than switched to.
/// </summary>
public sealed record GitBranchRow(GitRefInfo Ref, GitWorktreeInfo? Worktree)
{
    public string Name => Ref.Name;
    public bool IsCurrent => Ref.IsHead;
    public bool IsRemote => Ref.IsRemote;
    public bool IsElsewhere => Worktree is not null && !IsCurrent;
    public string Detail => Ref.UpstreamText.Length > 0 ? Ref.RelativeDate + " · " + Ref.UpstreamText : Ref.RelativeDate;

    /// <summary>The mark at the end of the row; empty for a local branch that can simply be switched to.</summary>
    public string Mark => IsCurrent ? "current" : IsElsewhere ? "in " + Worktree!.FolderName : IsRemote ? "remote" : "";
    public string ToolTip => IsCurrent
        ? "The branch this window is on. Last commit: " + Ref.Subject
        : IsElsewhere
            ? $"Open the worktree that has this branch checked out: {GitWorktreePaths.Normalize(Worktree!.Path)}"
            : IsRemote
                ? $"Create {Ref.RemoteBranch} to track this branch and switch to it. Last commit: {Ref.Subject}"
                : "Switch to this branch. Last commit: " + Ref.Subject;

    /// <summary>What a new worktree would check out for this branch.</summary>
    public GitWorktreeBranchChoice WorktreeChoice => new(IsRemote ? GitWorktreeBranchKind.Remote : GitWorktreeBranchKind.Local, Name);

    /// <summary>
    /// The branches to list: the current one, the other local ones, then the remote ones without a local branch, each group with the
    /// newest commit first, holding <paramref name="filter"/> in their name.
    /// </summary>
    public static IReadOnlyList<GitBranchRow> List(IReadOnlyList<GitRefInfo> refs, IReadOnlyList<GitWorktreeInfo> worktrees, string filter)
    {
        var locals = refs.Where(r => r.IsLocal).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. refs.Where(r => r.IsLocal || (r.IsRemote && r.Name.Contains('/', StringComparison.Ordinal) && !locals.Contains(r.RemoteBranch)))
                .Where(r => r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.IsHead)
                .ThenBy(r => r.IsRemote)
                .ThenByDescending(r => DateTimeOffset.TryParse(r.Date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? date : DateTimeOffset.MinValue)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new GitBranchRow(r, r.IsLocal ? GitWorktreePlan.CheckedOutIn(r.Name, worktrees) : null)),
        ];
    }
}
