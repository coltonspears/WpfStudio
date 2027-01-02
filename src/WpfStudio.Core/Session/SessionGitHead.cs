using WpfStudio.Core.IO;

namespace WpfStudio.Core.Session;

/// <summary>
/// The branch a workspace is on, read from Git's <c>HEAD</c> file rather than by running Git: it costs one small read, so it can be
/// read again whenever the file changes. Worktrees and submodules, whose <c>.git</c> is a file pointing elsewhere, are followed.
/// </summary>
public static class SessionGitHead
{
    /// <summary>The <c>HEAD</c> file of the repository holding <paramref name="workspacePath"/> (a solution, project or folder), or null outside one.</summary>
    public static string? FindHeadFile(string workspacePath)
    {
        try
        {
            var full = Path.GetFullPath(workspacePath);
            for (var directory = Directory.Exists(full) ? full : Path.GetDirectoryName(full); directory is not null; directory = Path.GetDirectoryName(directory))
            {
                var dotGit = Path.Combine(directory, ".git");
                if (Directory.Exists(dotGit)) return File.Exists(Path.Combine(dotGit, "HEAD")) ? Path.Combine(dotGit, "HEAD") : null;
                if (File.Exists(dotGit)) return FollowGitFile(dotGit);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    /// <summary>
    /// The folder of the repository, or of its linked worktree, that holds <paramref name="workspacePath"/>; null outside one.
    /// </summary>
    /// <param name="workspacePath">A solution, project or folder.</param>
    public static string? FindRoot(string workspacePath)
    {
        if (FindHeadFile(workspacePath) is null)
        {
            return null;
        }

        var directory = Path.GetFullPath(workspacePath);
        while (directory is not null && !Path.Exists(Path.Combine(directory, ".git")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory;
    }

    /// <summary>A <c>.git</c> file says <c>gitdir: &lt;path&gt;</c>, absolute or relative to the file's folder.</summary>
    private static string? FollowGitFile(string dotGit)
    {
        var line = SharedFile.ReadAllText(dotGit).Split('\n').FirstOrDefault()?.Trim();
        if (line is null || !line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase)) return null;
        var target = line["gitdir:".Length..].Trim();
        if (target.Length == 0) return null;
        var head = Path.Combine(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dotGit)!, target)), "HEAD");
        return File.Exists(head) ? head : null;
    }

    /// <summary>The branch <paramref name="headFile"/> names, or null for a detached HEAD or a file that cannot be read.</summary>
    public static string? ReadBranch(string headFile)
    {
        try { return BranchOf(SharedFile.ReadAllText(headFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The branch in the text of a HEAD file: <c>ref: refs/heads/feature/x</c> is <c>feature/x</c>; a commit id is no branch.</summary>
    public static string? BranchOf(string head)
    {
        const string Prefix = "ref: refs/heads/";
        var text = head.Trim();
        return text.StartsWith(Prefix, StringComparison.Ordinal) && text.Length > Prefix.Length ? text[Prefix.Length..] : null;
    }

    /// <summary>What to call the place <paramref name="headFile"/> is at: the branch, or "detached at 1a2b3c4". Null when it cannot be read or says neither.</summary>
    public static string? Describe(string headFile)
    {
        try { return DescriptionOf(SharedFile.ReadAllText(headFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary><see cref="Describe"/> for the text of a HEAD file.</summary>
    public static string? DescriptionOf(string head)
    {
        var text = head.Trim();
        return BranchOf(text) ?? (text.Length is 40 or 64 && text.All(char.IsAsciiHexDigit) ? "detached at " + text[..7] : null);
    }

    /// <summary>
    /// The folder name of the linked worktree whose <c>HEAD</c> this is (<c>.git/worktrees/&lt;name&gt;/HEAD</c>); null for the main
    /// worktree. The file <c>gitdir</c> beside it says where the worktree is; Git's own name for it can differ from its folder's.
    /// </summary>
    public static string? WorktreeName(string headFile)
    {
        var folder = Path.GetDirectoryName(headFile);
        if (folder is null || Path.GetFileName(Path.GetDirectoryName(folder)) != "worktrees") return null;
        try
        {
            var dotGit = SharedFile.ReadAllText(Path.Combine(folder, "gitdir")).Trim();
            if (Path.GetFileName(Path.GetDirectoryName(dotGit)) is { Length: > 0 } name) return name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return Path.GetFileName(folder);
    }
}
