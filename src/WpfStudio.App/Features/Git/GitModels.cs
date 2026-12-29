using System.Globalization;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

public sealed record GitCommitDetails(string Id, IReadOnlyList<string> Parents, string Author, string AuthorEmail, string AuthorDate,
    string Committer, string CommitDate, string Message, IReadOnlyList<GitCommitFile> Files)
{
    public string ShortId => Id[..Math.Min(10, Id.Length)];
    public string Subject => Message.Split('\n', 2)[0].TrimEnd('\r');
    public string Body => Message.Contains('\n') ? Message.Split('\n', 2)[1].Trim() : "";
    public bool HasLongBody => Body.Length > 160 || Body.Count(c => c == '\n') >= 2;
    public string DisplayDate => DateTimeOffset.TryParse(AuthorDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? $"{date.LocalDateTime:dddd, MMM d, yyyy · HH:mm} ({GitText.Relative(date)})" : AuthorDate;
    public string ParentText => Parents.Count == 0 ? "Root commit" : (Parents.Count > 1 ? "Merge of " : "Parent ") + string.Join(", ", Parents.Select(p => p[..Math.Min(8, p.Length)]));
    public string Initials => GitText.Initials(Author);
    public int AvatarIndex => GitText.AvatarIndex(Author);
    public int Added => Files.Sum(file => file.Added ?? 0);
    public int Deleted => Files.Sum(file => file.Deleted ?? 0);
    public string Stats => $"{Files.Count} file{(Files.Count == 1 ? "" : "s")} changed" + (Added > 0 ? $" · +{Added}" : "") + (Deleted > 0 ? $" −{Deleted}" : "");
}

/// <summary>
/// A diff to display. <see cref="Text"/> is Git's patch; <see cref="Before"/>/<see cref="After"/> hold both file
/// versions for the side-by-side view (null when that side does not exist). <see cref="Message"/> replaces the
/// view for binary or oversized content.
/// </summary>
public sealed record GitDiff(string Title, string Path, string Text, string? Before = null, string? After = null,
    string? OldLabel = null, string? NewLabel = null, string? Message = null)
{
    public bool HasVersions => Before is not null || After is not null;
}

/// <param name="RemoteName">The remote <paramref name="Remote"/> was read from: the upstream's, else origin, else the only one.</param>
/// <param name="Ahead">Commits on the branch that its upstream does not have yet.</param>
public sealed record GitSnapshot(string? Root, string Branch, string? Upstream, string Tracking,
    IReadOnlyList<GitChange> Changes, IReadOnlyList<string> Branches, IReadOnlyList<GitCommit> History, string Message,
    WpfStudio.Core.Git.GitRemote? Remote = null, GitOperation Operation = GitOperation.None, string? RemoteName = null, int Ahead = 0, int Behind = 0)
{
    public static GitSnapshot Unavailable(string message) => new(null, "No repository", null, "", [], [], [], message);
    /// <summary>The workspace's folder when it is in no repository and Git could make it one.</summary>
    public string? Initializable { get; init; }
    /// <summary>Branches, tags, stashes and the remembered Pull mode, for the Branches and Stashes tabs.</summary>
    public GitDailyState Daily { get; init; } = GitDailyState.Empty;
}

/// <param name="Refs">Local and remote branches and tags, newest commit first.</param>
/// <param name="PullMode">How Pull integrates, as last chosen in WpfStudio for this repository.</param>
public sealed record GitDailyState(IReadOnlyList<GitRefInfo> Refs, IReadOnlyList<GitStash> Stashes, GitPullMode PullMode)
{
    public static GitDailyState Empty { get; } = new([], [], GitPullMode.FastForwardOnly);
}

/// <summary>
/// The refusal when the working tree has changes that a switch, pull or history action would have to overwrite or carry along.
/// It stays a plain <see cref="InvalidOperationException"/>, as callers have always caught, and is recognised by a mark in its data.
/// </summary>
public static class GitLocalChanges
{
    private const string Mark = "WpfStudio.GitLocalChanges";

    public static InvalidOperationException Create()
    {
        var exception = new InvalidOperationException("Commit or stash your changes first; Stash and retry puts them aside for you. WpfStudio keeps all working files intact.");
        exception.Data[Mark] = true;
        return exception;
    }

    public static bool Is(Exception exception) => exception.Data.Contains(Mark);
}

/// <summary>
/// Marks a failure that came after the action had already changed working files (stashed them, or moved some to the Recycle Bin),
/// so the editors reload them. A plain refusal changes nothing and is not marked.
/// </summary>
public static class GitFilesChanged
{
    private const string Mark = "WpfStudio.GitFilesChanged";

    public static TException Set<TException>(TException exception) where TException : Exception
    {
        exception.Data[Mark] = true;
        return exception;
    }

    public static bool Is(Exception exception) => exception.Data.Contains(Mark);
}

/// <summary>The last commit, for amending and undoing it.</summary>
/// <param name="PushedTo">A remote branch that already has this commit; null when it is only local.</param>
/// <param name="Files">What the commit holds now, relative to its parent: added, modified, deleted paths.</param>
public sealed record GitLastCommit(string Id, string Message, string? PushedTo, bool HasParent, IReadOnlyList<GitCommitFile> Files)
{
    public string Subject => Message.Split('\n', 2)[0].TrimEnd('\r');
    public bool IsPushed => PushedTo is not null;
}

/// <summary>What moving the branch to another commit leaves behind, for Reset's confirmation.</summary>
/// <param name="Commits">Commits on the branch after the target, newest first, as "abc1234 Subject".</param>
/// <param name="ChangedFiles">Files with uncommitted changes (a hard reset discards them).</param>
/// <param name="Overwritten">Untracked or ignored files a hard reset would write over or remove, because the target commit tracks them.</param>
public sealed record GitResetImpact(IReadOnlyList<string> Commits, IReadOnlyList<string> ChangedFiles, string? PushedTo, IReadOnlyList<string> Overwritten);

/// <summary>One choice in a dropdown: the value bound to the view model and the words shown for it.</summary>
public sealed record GitChoice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A multi-step Git operation that stopped for conflicts and must be continued or aborted.</summary>
public enum GitOperation { None, Merge, Rebase, CherryPick, Revert }

/// <summary>
/// A file's repository, its path relative to the root, and its committed text. <see cref="IsTracked"/> means the path
/// exists in HEAD; <see cref="HeadText"/> is then null only for binary or oversized files.
/// </summary>
public sealed record GitFileBase(string Root, string RelativePath, string? HeadText, bool IsTracked, string? HeadCommit, WpfStudio.Core.Git.GitRemote? Remote);

/// <summary>A conflicted file's current text and the conflict blocks found in it.</summary>
public sealed record GitConflictFile(string Root, string RelativePath, string FullPath, string Text, IReadOnlyList<WpfStudio.Core.Git.ConflictBlock> Blocks);
