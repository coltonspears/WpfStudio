using System.Text;

namespace WpfStudio.Core.Git;

/// <summary>
/// One working tree of a repository as <c>git worktree list --porcelain</c> describes it. <paramref name="BranchRef"/> is the full
/// name (<c>refs/heads/x</c>); a detached or bare one has none. A worktree whose folder was deleted is reported prunable.
/// </summary>
public sealed record GitWorktreeInfo(string Path, string? Head = null, string? BranchRef = null, bool IsDetached = false, bool IsBare = false,
    bool IsLocked = false, string? LockReason = null, bool IsPrunable = false, string? PrunableReason = null)
{
    /// <summary>The checked-out branch as people say it (<c>feature/x</c>); null when detached or bare.</summary>
    public string? Branch => BranchRef is null ? null : BranchRef.StartsWith("refs/heads/", StringComparison.Ordinal) ? BranchRef["refs/heads/".Length..] : BranchRef;

    /// <summary>The worktree's own folder name, the part that tells worktrees apart in a list.</summary>
    public string FolderName
    {
        get
        {
            var trimmed = Path.TrimEnd('/', '\\');
            var slash = trimmed.LastIndexOfAny(['/', '\\']);
            return trimmed.Length == 0 ? Path : slash < 0 ? trimmed : trimmed[(slash + 1)..];
        }
    }

    public string ShortHead => Head is null ? "" : Head[..Math.Min(7, Head.Length)];
    /// <summary>"feature/x", "detached at 1a2b3c4", "bare" or "no commits yet".</summary>
    public string BranchText => Branch ?? (IsBare ? "bare" : Head is null || Head.Trim('0').Length == 0 ? "no commits yet" : "detached at " + ShortHead);
}

/// <summary>A worktree with what the list shows beside it: whether it is the main one, the one this window is in, and whether its folder is gone.</summary>
public sealed record GitWorktreeState(GitWorktreeInfo Info, bool IsMain, bool IsCurrent, bool IsMissing)
{
    /// <summary>Why it cannot be opened in this window; null when it can.</summary>
    public string? OpenHereProblem => IsCurrent ? "This window is already working in this worktree." : CommonOpenProblem;
    /// <summary>Why it cannot be opened in another window; null when it can (a solution or project must still be found in it).</summary>
    public string? NewWindowProblem => CommonOpenProblem;
    private string? CommonOpenProblem => IsMissing ? "Its folder is missing. Prune missing worktrees to forget it." : Info.IsBare ? "A bare repository has no working files to open." : null;

    /// <summary>Why it cannot be removed; null when it can.</summary>
    public string? RemoveProblem =>
        IsMain ? "The main worktree holds the repository itself and cannot be removed."
        : IsCurrent ? "This window is working in this worktree. Open another one here first."
        : IsMissing ? "Its folder is already gone. Use Prune missing to forget it."
        : Info.IsLocked ? "It is locked. Unlock it first." : null;

    public string? LockProblem => IsMain ? "Git does not lock the main worktree." : Info.IsLocked ? "It is already locked." : null;
    public string? UnlockProblem => Info.IsLocked ? null : "It is not locked.";
    /// <summary>The reason shown on the "locked" mark.</summary>
    public string LockText => Info.LockReason is { Length: > 0 } reason ? "Locked: " + reason : "Locked, without a reason given.";
    /// <summary>The reason shown on the "missing" mark.</summary>
    public string MissingText => Info.PrunableReason is { Length: > 0 } reason ? "Missing: " + reason : "Its folder no longer exists.";
}

/// <summary>Reads <c>git worktree list --porcelain</c>, with or without <c>-z</c>.</summary>
public static class GitWorktreeListParser
{
    /// <summary>
    /// Each worktree is a record of attribute lines (<c>worktree</c>, <c>HEAD</c>, <c>branch</c>, <c>detached</c>, <c>bare</c>,
    /// <c>locked</c>, <c>prunable</c>) and records end with an empty line. With <c>-z</c> every line ends with a NUL instead, so
    /// paths and reasons may hold newlines; without it Git quotes a reason that needs it, C style. Unknown attributes are skipped,
    /// so a newer Git's additions do not break the list.
    /// </summary>
    public static IReadOnlyList<GitWorktreeInfo> Parse(string text)
    {
        var nul = text.Contains('\0', StringComparison.Ordinal);
        var result = new List<GitWorktreeInfo>();
        GitWorktreeInfo? current = null;
        foreach (var raw in nul ? text.Split('\0') : text.Split('\n'))
        {
            var field = nul ? raw : raw.TrimEnd('\r');
            if (field.Length == 0)
            {
                Flush();
                continue;
            }
            var space = field.IndexOf(' ', StringComparison.Ordinal);
            var key = space < 0 ? field : field[..space];
            var value = space < 0 ? null : field[(space + 1)..];
            if (key == "worktree")
            {
                Flush();
                current = new(value ?? "");
                continue;
            }
            if (current is null) continue;
            current = key switch
            {
                "HEAD" => current with { Head = value },
                "branch" => current with { BranchRef = value },
                "detached" => current with { IsDetached = true },
                "bare" => current with { IsBare = true },
                "locked" => current with { IsLocked = true, LockReason = Reason(value, nul) },
                "prunable" => current with { IsPrunable = true, PrunableReason = Reason(value, nul) },
                _ => current
            };
        }
        Flush();
        return result;

        void Flush()
        {
            if (current is { Path.Length: > 0 }) result.Add(current);
            current = null;
        }
    }

    private static string? Reason(string? value, bool nul) => string.IsNullOrEmpty(value) ? null : nul ? value : Unquote(value);

    /// <summary>Undoes Git's C-style quoting (<c>"line one\nline two"</c>, octal bytes for UTF-8); text that is not quoted is returned as it is.</summary>
    public static string Unquote(string text)
    {
        if (text.Length < 2 || text[0] != '"' || text[^1] != '"') return text;
        // Octal escapes are the bytes of one UTF-8 letter; they are gathered and decoded together.
        var builder = new StringBuilder(text.Length);
        var bytes = new List<byte>();
        var end = text.Length - 1;
        for (var i = 1; i < end; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 3 < end && text[i + 1] is >= '0' and <= '3' && IsOctal(text[i + 2]) && IsOctal(text[i + 3]))
            {
                bytes.Add((byte)((text[i + 1] - '0') * 64 + (text[i + 2] - '0') * 8 + (text[i + 3] - '0')));
                i += 3;
                continue;
            }
            FlushBytes();
            if (c != '\\' || i + 1 >= end)
            {
                builder.Append(c);
                continue;
            }
            var next = text[++i];
            builder.Append(next switch { 'a' => '\a', 'b' => '\b', 't' => '\t', 'n' => '\n', 'v' => '\v', 'f' => '\f', 'r' => '\r', _ => next });
        }
        FlushBytes();
        return builder.ToString();

        void FlushBytes()
        {
            if (bytes.Count == 0) return;
            builder.Append(Encoding.UTF8.GetString(bytes.ToArray()));
            bytes.Clear();
        }
        static bool IsOctal(char c) => c is >= '0' and <= '7';
    }

    /// <summary>
    /// The list with what each row shows: Git lists the main worktree first; <paramref name="currentRoot"/> is the top of the worktree
    /// this window works in (<c>git rev-parse --show-toplevel</c>), so both paths come from Git and compare alike.
    /// </summary>
    public static IReadOnlyList<GitWorktreeState> Describe(IReadOnlyList<GitWorktreeInfo> worktrees, string? currentRoot, Func<string, bool> folderExists) =>
        [.. worktrees.Select((worktree, index) => new GitWorktreeState(worktree, index == 0,
            currentRoot is not null && GitWorktreePaths.Same(worktree.Path, currentRoot), worktree.IsPrunable || (!worktree.IsBare && !folderExists(worktree.Path))))];

    /// <summary>How many files <c>git status --porcelain=v1 -z</c> reports as changed, staged or new.</summary>
    public static int CountChanges(string statusZ) => GitOutput.ParseStatus(statusZ).Count;
}

/// <summary>Paths as Git prints them (forward slashes) and as Windows writes them, brought to one form to compare.</summary>
public static class GitWorktreePaths
{
    /// <summary>Windows and macOS file systems ignore case by default; Linux does not.</summary>
    private static StringComparison Comparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>A full path with this system's separators and no trailing separator (except at a drive or file-system root). Empty stays empty.</summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (System.IO.Path.DirectorySeparatorChar == '\\') path = path.Replace('/', '\\');
        var full = System.IO.Path.GetFullPath(path);
        var root = System.IO.Path.GetPathRoot(full) ?? "";
        var trimmed = full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        return trimmed.Length < root.Length ? root : trimmed;
    }

    public static bool Same(string a, string b) => string.Equals(Normalize(a), Normalize(b), Comparison);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or lies anywhere under it.</summary>
    public static bool IsInside(string path, string folder)
    {
        var (inner, outer) = (Normalize(path), Normalize(folder));
        if (inner.Length == 0 || outer.Length == 0) return false;
        if (string.Equals(inner, outer, Comparison)) return true;
        var prefix = outer.EndsWith(System.IO.Path.DirectorySeparatorChar) ? outer : outer + System.IO.Path.DirectorySeparatorChar;
        return inner.StartsWith(prefix, Comparison);
    }
}
