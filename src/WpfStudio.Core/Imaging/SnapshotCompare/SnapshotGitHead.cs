using WpfStudio.Core.IO;

namespace WpfStudio.Core.Imaging.SnapshotCompare;

/// <summary>
/// The commit checked out in the repository that holds a folder, read from the repository's files rather than by
/// running Git, so that approving a snapshot starts no process. Null outside a repository or when it cannot be read.
/// </summary>
public static class SnapshotGitHead
{
    public static string? Read(string directory)
    {
        try
        {
            for (var folder = new DirectoryInfo(Path.GetFullPath(directory)); folder is not null; folder = folder.Parent)
            {
                string dotGit = Path.Combine(folder.FullName, ".git");
                string? gitDirectory = Directory.Exists(dotGit) ? dotGit : File.Exists(dotGit) ? LinkedDirectory(dotGit, folder.FullName) : null;
                if (gitDirectory is null) continue;
                return Resolve(gitDirectory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    /// <summary>A worktree or submodule has a <c>.git</c> file that names its real Git folder.</summary>
    private static string? LinkedDirectory(string file, string folder)
    {
        string text = SharedFile.ReadAllText(file).Trim();
        const string prefix = "gitdir:";
        if (!text.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string path = text[prefix.Length..].Trim();
        return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(folder, path));
    }

    private static string? Resolve(string gitDirectory)
    {
        string headFile = Path.Combine(gitDirectory, "HEAD");
        if (!File.Exists(headFile)) return null;
        string head = SharedFile.ReadAllText(headFile).Trim();
        if (IsCommit(head)) return head.ToLowerInvariant();
        const string prefix = "ref:";
        if (!head.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string reference = head[prefix.Length..].Trim();
        if (reference.Length == 0 || reference.Contains("..", StringComparison.Ordinal)) return null;
        // A worktree keeps its own HEAD; branches and packed references live in the shared folder.
        string common = gitDirectory;
        string commonFile = Path.Combine(gitDirectory, "commondir");
        if (File.Exists(commonFile))
        {
            string named = SharedFile.ReadAllText(commonFile).Trim();
            common = Path.GetFullPath(Path.IsPathRooted(named) ? named : Path.Combine(gitDirectory, named));
        }
        string[] folders = gitDirectory == common ? [gitDirectory] : [gitDirectory, common];
        foreach (string folder in folders)
        {
            string loose = Path.Combine(folder, reference.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(loose) && SharedFile.ReadAllText(loose).Trim() is { } value && IsCommit(value)) return value.ToLowerInvariant();
        }
        string packed = Path.Combine(common, "packed-refs");
        if (!File.Exists(packed)) return null;
        foreach (string line in SharedFile.ReadAllText(packed).Split('\n'))
        {
            if (line.Length == 0 || line[0] is '#' or '^') continue;
            int space = line.IndexOf(' ');
            if (space > 0 && line.AsSpan(space + 1).Trim().SequenceEqual(reference) && IsCommit(line[..space])) return line[..space].ToLowerInvariant();
        }
        return null;
    }

    private static bool IsCommit(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigit);
}
