using System.Globalization;

namespace WpfStudio.Core.Git;

/// <summary>What a reflog entry recorded, read from the start of its message (<c>reset: moving to HEAD~2</c> is a reset).</summary>
public enum GitRecoverAction { Other, Commit, Amend, Merge, Checkout, Reset, RebaseStart, Rebase, RebaseFinish, Pull, CherryPick, Revert, Branch, Clone }

/// <summary>
/// One entry of a reflog: where HEAD or a branch pointed after something happened, newest first. <paramref name="Selector"/> is the
/// name Git gives it now (<c>HEAD@{3}</c>), which shifts as new entries arrive, so actions use <paramref name="Id"/>.
/// <paramref name="ReflogSubject"/> is what the reflog says happened (<c>commit (amend): Fix the title</c>); <paramref name="CommitSubject"/>
/// is the first line of the commit's own message. <paramref name="When"/> is when the entry was written, <paramref name="AuthorTime"/>
/// when the commit was first written.
/// </summary>
public sealed record GitRecoverEntry(int Index, string Selector, string Id, GitRecoverAction Action, string Badge, string ReflogSubject,
    DateTimeOffset When, DateTimeOffset AuthorTime, string CommitSubject, int ParentCount)
{
    /// <summary>No branch, remote branch or tag reaches the commit: once the reflog entry expires, Git deletes it.</summary>
    public bool IsLost { get; init; }
    public string ShortId => Id[..Math.Min(7, Id.Length)];

    /// <summary>The reflog message after its action word, such as <c>moving to HEAD~2</c>; the whole message when it has none.</summary>
    public string Detail
    {
        get
        {
            var colon = ReflogSubject.IndexOf(": ", StringComparison.Ordinal);
            return colon < 0 ? ReflogSubject : ReflogSubject[(colon + 2)..];
        }
    }

    /// <summary>
    /// The line a list shows: the commit's subject for an entry that wrote a commit, where the reflog moved for a checkout or reset,
    /// and the whole reflog message otherwise, since "merge topic: Fast-forward" names the branch only before its colon.
    /// </summary>
    public string Summary => Action switch
    {
        GitRecoverAction.Commit or GitRecoverAction.Amend or GitRecoverAction.CherryPick or GitRecoverAction.Revert or GitRecoverAction.Rebase => CommitSubject,
        GitRecoverAction.Merge when ReflogSubject.StartsWith("commit", StringComparison.OrdinalIgnoreCase) => CommitSubject,
        GitRecoverAction.Checkout or GitRecoverAction.Reset or GitRecoverAction.Branch or GitRecoverAction.Clone or GitRecoverAction.RebaseStart or GitRecoverAction.RebaseFinish => Detail,
        _ => ReflogSubject,
    };
}

/// <summary>A stash commit that no stash entry holds any more: dropped, popped or cleared, but not yet deleted by Git.</summary>
/// <param name="ParentCount">Two for a stash of tracked files; three when it also saved untracked files.</param>
public sealed record GitRecoverStash(string Id, int ParentCount, DateTimeOffset When, string Subject)
{
    public string ShortId => Id[..Math.Min(7, Id.Length)];

    /// <summary>The branch it was made on, from Git's subject ("On main: …" or "WIP on main: …").</summary>
    public string Branch
    {
        get
        {
            var text = Subject.StartsWith("WIP on ", StringComparison.Ordinal) ? Subject[7..] : Subject.StartsWith("On ", StringComparison.Ordinal) ? Subject[3..] : "";
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            return colon > 0 ? text[..colon] : "";
        }
    }

    /// <summary>The message given when stashing, or the commit Git named for a stash made without one.</summary>
    public string Message
    {
        get
        {
            var colon = Subject.IndexOf(": ", StringComparison.Ordinal);
            var message = colon >= 0 && Branch.Length > 0 ? Subject[(colon + 2)..] : Subject;
            return Subject.StartsWith("WIP on ", StringComparison.Ordinal) ? "Work in progress · " + message : message;
        }
    }

    public bool HasUntrackedFiles => ParentCount == 3;
}

/// <summary>
/// The arguments of the reflog and stash reads, and their parsers, built and checked without running Git. Every format is NUL
/// separated with a fixed number of fields a record, and every number Git prints is a Unix time, so nothing depends on the
/// machine's language, code page or time zone, and no commit message can break a record.
/// </summary>
public static class GitRecoverReflog
{
    /// <summary>
    /// For <c>git reflog show --date=unix</c>: id, selector, reflog subject, author time, commit subject, parents. With
    /// <c>--date</c> Git writes the selector as <c>HEAD@{1734567890}</c>, the entry's own time, which no other placeholder gives;
    /// the <c>HEAD@{n}</c> form is rebuilt from the entry's place in the list.
    /// </summary>
    public const string Format = "--format=%H%x00%gd%x00%gs%x00%at%x00%s%x00%P%x00";
    private const int Fields = 6;

    /// <summary>For the dropped stash candidates: id, parents, commit time, subject.</summary>
    public const string StashFormat = "--format=%H%x00%P%x00%ct%x00%s%x00";
    private const int StashFields = 4;

    /// <summary>
    /// <c>git reflog show</c> for HEAD (<paramref name="branch"/> null) or one local branch, newest first, at most <paramref name="limit"/>
    /// entries. The branch is given as its full ref name so a tag or a file of the same name cannot be taken for it.
    /// </summary>
    public static string[] Arguments(string? branch, int limit)
    {
        if (branch is not null) RequireBranch(branch);
        return ["reflog", "show", "--date=unix", "--no-show-signature", $"--max-count={Math.Max(1, limit)}", Format, branch is null ? "HEAD" : "refs/heads/" + branch, "--"];
    }

    /// <summary>A branch name read from Git's own list, refused before it reaches a command line if it could be anything else.</summary>
    public static void RequireBranch(string branch)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-') || branch.Any(c => c < ' ' || c == '\u007f')) throw new ArgumentException("Choose a branch from the list.", nameof(branch));
    }

    /// <summary>
    /// Reads <see cref="Format"/>. Git ends each record with a newline after its last NUL, which is trimmed from the next record's id.
    /// <paramref name="name"/> is what the selectors are named after: <c>HEAD</c> or the branch.
    /// </summary>
    public static IReadOnlyList<GitRecoverEntry> Parse(string text, string name)
    {
        var fields = text.Split('\0');
        var entries = new List<GitRecoverEntry>();
        for (var i = 0; i + Fields - 1 < fields.Length; i += Fields)
        {
            var id = fields[i].TrimStart('\r', '\n').Trim();
            if (!IsCommitId(id)) continue;
            var authorTime = UnixTime(fields[i + 3]) ?? DateTimeOffset.UnixEpoch;
            var selector = fields[i + 1];
            var open = selector.LastIndexOf('{');
            var close = selector.LastIndexOf('}');
            var when = open >= 0 && close > open ? UnixTime(selector[(open + 1)..close]) ?? authorTime : authorTime;
            var subject = fields[i + 2];
            var (action, badge) = Classify(subject);
            var index = entries.Count;
            entries.Add(new(index, $"{name}@{{{index}}}", id, action, badge, subject, when, authorTime, fields[i + 4],
                fields[i + 5].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length));
        }
        return entries;
    }

    /// <summary>
    /// What happened, from a reflog message, and the word the list's badge shows. Git writes the action before the first ": "
    /// (<c>checkout: moving from main to topic</c>, <c>merge topic: Fast-forward</c>); a branch name cannot hold ':', so the first
    /// ": " is always the end of it, whatever the commit message after it says. A rebase's steps carry the step in brackets,
    /// after the command that ran it, which a pull with rebase spells <c>pull --rebase (finish)</c>.
    /// </summary>
    public static (GitRecoverAction Action, string Badge) Classify(string reflogSubject)
    {
        var colon = reflogSubject.IndexOf(": ", StringComparison.Ordinal);
        var key = (colon < 0 ? reflogSubject : reflogSubject[..colon]).Trim().ToLowerInvariant();
        var rebaseLike = key.StartsWith("rebase", StringComparison.Ordinal) || key.StartsWith("pull", StringComparison.Ordinal) && key.Contains('(', StringComparison.Ordinal);
        if (rebaseLike && (key.EndsWith("(finish)", StringComparison.Ordinal) || key.StartsWith("rebase finished", StringComparison.Ordinal))) return (GitRecoverAction.RebaseFinish, "rebase done");
        if (rebaseLike && key.EndsWith("(start)", StringComparison.Ordinal)) return (GitRecoverAction.RebaseStart, "rebase start");
        if (rebaseLike) return (GitRecoverAction.Rebase, "rebase");
        var word = key.Split(' ', 2)[0];
        return word switch
        {
            "commit" when key.Contains("(amend)", StringComparison.Ordinal) => (GitRecoverAction.Amend, "amend"),
            "commit" when key.Contains("(merge)", StringComparison.Ordinal) => (GitRecoverAction.Merge, "merge"),
            "commit" when key.Contains("(cherry-pick)", StringComparison.Ordinal) => (GitRecoverAction.CherryPick, "cherry-pick"),
            "commit" => (GitRecoverAction.Commit, "commit"),
            "merge" => (GitRecoverAction.Merge, "merge"),
            "checkout" or "switch" => (GitRecoverAction.Checkout, "checkout"),
            "reset" => (GitRecoverAction.Reset, "reset"),
            "pull" => (GitRecoverAction.Pull, "pull"),
            "initial" when key == "initial pull" => (GitRecoverAction.Pull, "pull"),
            "cherry-pick" => (GitRecoverAction.CherryPick, "cherry-pick"),
            "revert" => (GitRecoverAction.Revert, "revert"),
            "branch" => (GitRecoverAction.Branch, "branch"),
            "clone" => (GitRecoverAction.Clone, "clone"),
            _ => (GitRecoverAction.Other, word.Length == 0 ? "other" : word[..Math.Min(16, word.Length)]),
        };
    }

    /// <summary>
    /// Reads <see cref="StashFormat"/> for the dangling commits <c>git fsck</c> found and keeps those shaped like a stash: two or three
    /// parents (the commit stashed on, the index, and the untracked files when saved) and Git's own subject, "WIP on branch: …" or
    /// "On branch: …". Newest first.
    /// </summary>
    public static IReadOnlyList<GitRecoverStash> ParseStashes(string text)
    {
        var fields = text.Split('\0');
        var stashes = new List<GitRecoverStash>();
        for (var i = 0; i + StashFields - 1 < fields.Length; i += StashFields)
        {
            var id = fields[i].TrimStart('\r', '\n').Trim();
            var parents = fields[i + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            var subject = fields[i + 3];
            if (!IsCommitId(id) || parents is not (2 or 3) || !IsStashSubject(subject)) continue;
            stashes.Add(new(id, parents, UnixTime(fields[i + 2]) ?? DateTimeOffset.UnixEpoch, subject));
        }
        return [.. stashes.OrderByDescending(stash => stash.When)];
    }

    public static bool IsStashSubject(string subject) =>
        (subject.StartsWith("WIP on ", StringComparison.Ordinal) || subject.StartsWith("On ", StringComparison.Ordinal)) && subject.Contains(": ", StringComparison.Ordinal);

    /// <summary>The ids in <c>git fsck</c> output of the commits nothing refers to ("dangling commit &lt;id&gt;").</summary>
    public static IReadOnlyList<string> ParseDanglingCommits(string fsckOutput) =>
        [.. fsckOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith("dangling commit ", StringComparison.Ordinal))
            .Select(line => line["dangling commit ".Length..].Trim())
            .Where(IsCommitId)
            .Distinct(StringComparer.Ordinal)];

    /// <summary>A full SHA-1 or SHA-256 commit id, and not the all-zero id Git writes for "nothing".</summary>
    public static bool IsCommitId(string id) => id.Length is 40 or 64 && id.All(Uri.IsHexDigit) && id.Any(c => c != '0');

    private static DateTimeOffset? UnixTime(string text) =>
        long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds) && seconds is > -62135596800 and < 253402300800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
}
