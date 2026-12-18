using System.Globalization;
using WpfStudio.App.Features.Git;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.GitRecover;

/// <summary>
/// One row of the window's list: a reflog entry, or a dropped stash after Find dropped stashes. What it shows is fixed when the row
/// is made; a reflog subject can quote a remote's address, so its credentials are redacted as in the Git pane's log.
/// </summary>
public sealed class GitRecoverRow
{
    public GitRecoverRow(GitRecoverEntry entry)
    {
        Entry = entry;
        Id = entry.Id;
        Badge = entry.Badge;
        Summary = GitDiagnosticSanitizer.Redact(entry.Summary);
        Selector = entry.Selector;
        When = entry.When;
        IsLost = entry.IsLost;
        ParentCount = entry.ParentCount;
        Subject = entry.CommitSubject;
        ToolTip = $"{entry.Selector} · {GitDiagnosticSanitizer.Redact(entry.ReflogSubject)}\nCommit {entry.ShortId} “{entry.CommitSubject}”, written {entry.AuthorTime.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)}";
    }

    public GitRecoverRow(GitRecoverStash stash)
    {
        Stash = stash;
        Id = stash.Id;
        Badge = "stash";
        Summary = (stash.Branch.Length > 0 ? stash.Branch + " · " : "") + stash.Message + (stash.HasUntrackedFiles ? " (with untracked files)" : "");
        Selector = "dropped stash";
        When = stash.When;
        IsLost = true;
        ParentCount = stash.ParentCount;
        Subject = stash.Subject;
        ToolTip = $"A stash no stash entry holds any more · {stash.ShortId}\n{stash.Subject}";
    }

    public GitRecoverEntry? Entry { get; }
    public GitRecoverStash? Stash { get; }
    public bool IsStash => Stash is not null;
    public string Id { get; }
    public string ShortId => Id[..Math.Min(7, Id.Length)];
    /// <summary>What happened, in one word or two: commit, amend, reset, rebase done, stash…</summary>
    public string Badge { get; }
    public string Summary { get; }
    /// <summary>The commit's own subject, for confirmations.</summary>
    public string Subject { get; }
    public string Selector { get; }
    public DateTimeOffset When { get; }
    public string RelativeTime => GitText.Relative(When);
    public string WhenText => When.LocalDateTime.ToString("f", CultureInfo.CurrentCulture);
    /// <summary>No branch, remote branch or tag has the commit.</summary>
    public bool IsLost { get; }
    public int ParentCount { get; }
    public string ToolTip { get; }
    /// <summary>The badge's colour group: moves of a branch that can lose commits stand out from ordinary commits.</summary>
    public bool IsRewrite => Entry?.Action is GitRecoverAction.Reset or GitRecoverAction.Amend or GitRecoverAction.Rebase or GitRecoverAction.RebaseStart or GitRecoverAction.RebaseFinish;
}
