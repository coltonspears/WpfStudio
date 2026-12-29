using System.Globalization;

namespace WpfStudio.Core.Git;

/// <summary>How Pull brings in the upstream's commits.</summary>
public enum GitPullMode { FastForwardOnly, Merge, Rebase }

/// <summary>What Reset keeps of the commits it moves the branch off: staged, unstaged, or nothing.</summary>
public enum GitResetMode { Soft, Mixed, Hard }

/// <summary>What a history search looks in. <see cref="Loaded"/> filters the commits already loaded without asking Git.</summary>
public enum GitHistorySearchKind { Loaded, Message, Author, Path, Lines, Text }

/// <summary>The arguments of the Git commands the Git pane runs for daily work, built and checked without running Git.</summary>
public static class GitWorkflow
{
    /// <summary>The repository's own Git config key where the Pull mode chosen in WpfStudio is kept. Git ignores it.</summary>
    public const string PullModeKey = "wpfstudio.pullmode";

    public static string[] Pull(GitPullMode mode) => mode switch
    {
        GitPullMode.Merge => ["pull", "--no-rebase", "--no-edit"],
        GitPullMode.Rebase => ["pull", "--rebase"],
        _ => ["pull", "--ff-only"]
    };

    public static string PullModeText(GitPullMode mode) => mode switch
    {
        GitPullMode.Merge => "merge", GitPullMode.Rebase => "rebase", _ => "fast-forward only"
    };

    public static string PullModeValue(GitPullMode mode) => mode switch { GitPullMode.Merge => "merge", GitPullMode.Rebase => "rebase", _ => "ff-only" };

    public static GitPullMode ParsePullMode(string? value) => value?.Trim() switch { "merge" => GitPullMode.Merge, "rebase" => GitPullMode.Rebase, _ => GitPullMode.FastForwardOnly };

    public static string[] Reset(GitResetMode mode, string commit)
    {
        RequireCommit(commit);
        return ["reset", mode switch { GitResetMode.Soft => "--soft", GitResetMode.Hard => "--hard", _ => "--mixed" }, "--quiet", commit, "--"];
    }

    /// <summary><c>git stash push</c>; the message goes on the command line as one argument.</summary>
    public static string[] StashPush(string? message, bool includeUntracked, bool keepIndex)
    {
        var arguments = new List<string> { "stash", "push" };
        if (includeUntracked) arguments.Add("--include-untracked");
        if (keepIndex) arguments.Add("--keep-index");
        if (!string.IsNullOrWhiteSpace(message)) { arguments.Add("--message"); arguments.Add(message.Trim()); }
        return [.. arguments];
    }

    /// <summary>A stash selector Git printed: <c>stash@{n}</c>. Anything else is refused before it reaches a command line.</summary>
    public static string RequireStash(string selector)
    {
        if (!selector.StartsWith("stash@{", StringComparison.Ordinal) || !selector.EndsWith('}') || !selector[7..^1].All(char.IsAsciiDigit) || selector.Length < 9)
            throw new ArgumentException("Not a stash reference.", nameof(selector));
        return selector;
    }

    /// <summary>The filter arguments of <c>git log</c> for a history search; empty for <see cref="GitHistorySearchKind.Loaded"/>.</summary>
    public static string[] HistorySearch(GitHistorySearchKind kind, string text)
    {
        text = text.Trim();
        if (text.Length == 0 || kind == GitHistorySearchKind.Loaded) return [];
        return kind switch
        {
            GitHistorySearchKind.Message => ["--regexp-ignore-case", "--fixed-strings", "--grep=" + text, "--"],
            GitHistorySearchKind.Author => ["--regexp-ignore-case", "--fixed-strings", "--author=" + text, "--"],
            // --follow keeps a file's history across renames; it takes exactly one path.
            GitHistorySearchKind.Path => ["--follow", "--", text.Replace('\\', '/')],
            GitHistorySearchKind.Lines => HistoryLines(text) is var (path, first, last)
                // Git shows each change of the lines by itself; the commits are enough here.
                ? ["--no-patch", $"-L{first},{last}:{path}"]
                : throw new InvalidOperationException("Write the lines behind the file's path, such as src/App.xaml.cs:12-20."),
            _ => ["-S" + text, "--"]
        };
    }

    /// <summary>A file's path and the lines behind it, as in <c>src/App.xaml.cs:12-20</c>; null when that is not what the text says.</summary>
    public static (string Path, int First, int Last)? HistoryLines(string text)
    {
        text = text.Trim();
        int colon = text.LastIndexOf(':');
        if (colon <= 0) return null;
        var lines = text.AsSpan(colon + 1);
        int dash = lines.IndexOf('-');
        if (!int.TryParse(dash < 0 ? lines : lines[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out int first) || first < 1) return null;
        int last = first;
        if (dash >= 0 && (!int.TryParse(lines[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out last) || last < first)) return null;
        return (text[..colon].Replace('\\', '/'), first, last);
    }

    public static string HistorySearchText(GitHistorySearchKind kind) => kind switch
    {
        GitHistorySearchKind.Message => "Message", GitHistorySearchKind.Author => "Author", GitHistorySearchKind.Path => "File path",
        GitHistorySearchKind.Lines => "Lines of a file",
        GitHistorySearchKind.Text => "Added or removed text", _ => "Loaded commits"
    };

    /// <summary>
    /// Folds staged changes into an earlier commit: a fixup commit, then a non-interactive autosquash rebase onto its parent.
    /// The rebase drops merge commits, so the caller refuses a commit with a merge after it.
    /// </summary>
    public static (string[] Commit, string[] Rebase) Fixup(string commit, bool isRoot)
    {
        RequireCommit(commit);
        return (["commit", "--fixup=" + commit],
            ["rebase", "--interactive", "--autosquash", "--autostash", .. isRoot ? new[] { "--root" } : [commit + "^"]]);
    }

    public static void RequireCommit(string commit)
    {
        if (commit.Length is not (40 or 64) || commit.Any(c => !Uri.IsHexDigit(c))) throw new ArgumentException("A full commit ID is required.", nameof(commit));
    }
}

/// <summary>
/// What Discard does to each file, decided from its status: restore from the index (working changes only), restore from HEAD
/// (staged and working changes), remove from the index (files HEAD does not have), and recycle working files that would
/// otherwise vanish (untracked or newly added). Conflicted files are refused: resolving or aborting is the way out of a merge.
/// </summary>
public sealed record GitDiscardPlan(IReadOnlyList<string> FromIndex, IReadOnlyList<string> FromHead, IReadOnlyList<string> RemoveFromIndex,
    IReadOnlyList<string> Recycle, IReadOnlyList<string> Refused)
{
    /// <param name="changes">Each change, and whether its staged part is discarded too (it is when chosen in the staged list or with Discard all).</param>
    /// <param name="hasHead">False in a repository without commits, where every staged file is new.</param>
    public static GitDiscardPlan Create(IEnumerable<(GitChange Change, bool IncludeStaged)> changes, bool hasHead)
    {
        var fromIndex = new List<string>(); var fromHead = new List<string>(); var remove = new List<string>(); var recycle = new List<string>(); var refused = new List<string>();
        foreach (var (change, staged) in changes)
        {
            var intentToAdd = change.IndexStatus == ' ' && change.WorkTreeStatus == 'A';
            if (change.IsConflict) refused.Add(change.Path);
            else if (change.IndexStatus == '?') recycle.Add(change.Path);
            else if (intentToAdd) { recycle.Add(change.Path); remove.Add(change.Path); }
            else if (!staged) { if (change.WorkTreeStatus != ' ') fromIndex.Add(change.Path); }
            else if (!hasHead || change.IndexStatus is 'A' or 'C' or 'R')
            {
                recycle.Add(change.Path); remove.Add(change.Path);
                if (change.IndexStatus == 'R' && change.OriginalPath is { } original && hasHead) fromHead.Add(original);
            }
            else fromHead.Add(change.Path);
        }
        static IReadOnlyList<string> Distinct(IEnumerable<string> paths) => [.. paths.Distinct(StringComparer.Ordinal)];
        var head = Distinct(fromHead);
        var removed = Distinct(remove);
        return new(Distinct(fromIndex.Except(head, StringComparer.Ordinal).Except(removed, StringComparer.Ordinal)), head, removed, Distinct(recycle), Distinct(refused));
    }

    public bool IsEmpty => FromIndex.Count == 0 && FromHead.Count == 0 && RemoveFromIndex.Count == 0 && Recycle.Count == 0;

    /// <summary>Every path the plan changes, for the editor reload and the before-discard hook.</summary>
    public IReadOnlyList<string> Paths => [.. FromIndex.Concat(FromHead).Concat(RemoveFromIndex).Concat(Recycle).Distinct(StringComparer.Ordinal)];

    /// <summary>The Git commands to run, in order, each reading its NUL-separated paths from standard input.</summary>
    public IEnumerable<(string[] Arguments, IReadOnlyList<string> Paths)> Commands()
    {
        string[] fromFile = ["--pathspec-from-file=-", "--pathspec-file-nul"];
        if (RemoveFromIndex.Count > 0) yield return (["rm", "--cached", "--force", "--quiet", "-r", .. fromFile], RemoveFromIndex);
        if (FromHead.Count > 0) yield return (["restore", "--source=HEAD", "--staged", "--worktree", .. fromFile], FromHead);
        if (FromIndex.Count > 0) yield return (["restore", "--worktree", .. fromFile], FromIndex);
    }

    /// <summary>The confirmation's account of what is lost, such as "3 files, 42 lines changed; 2 untracked files go to the Recycle Bin."</summary>
    /// <param name="lines">Changed lines per path (from numstat) for the tracked files.</param>
    /// <param name="recycleTarget">Where recycled files go, such as "the Recycle Bin".</param>
    public string Describe(IReadOnlyDictionary<string, int> lines, string recycleTarget)
    {
        var tracked = FromIndex.Concat(FromHead).Concat(RemoveFromIndex.Except(Recycle, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        var untracked = Recycle.Except(RemoveFromIndex, StringComparer.Ordinal).Count();
        var added = Recycle.Count - untracked;
        var parts = new List<string>();
        if (tracked.Count > 0)
        {
            var count = tracked.Sum(path => lines.TryGetValue(path, out var n) ? n : 0);
            parts.Add($"{Plural(tracked.Count, "file")}, {Plural(count, "line")} changed");
        }
        if (untracked > 0) parts.Add($"{Plural(untracked, "untracked file")} will be moved to {recycleTarget}");
        if (added > 0) parts.Add($"{Plural(added, "new file")} will be unstaged and moved to {recycleTarget}");
        if (Refused.Count > 0) parts.Add($"{Plural(Refused.Count, "conflicted file")} kept (resolve or abort instead)");
        return parts.Count == 0 ? "Nothing to discard." : string.Join("; ", parts) + ".";
    }

    internal static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
