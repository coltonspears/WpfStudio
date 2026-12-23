namespace WpfStudio.Core.Projects;

/// <summary>
/// The solutions and solution filters in the same repository as a workspace, for moving between them. The search looks a few folders
/// deep and stops at a limit, so a large repository costs no more than a small one.
/// </summary>
public static class NearbySolutions
{
    private const int MaximumDepth = 4;
    private const int MaximumFolders = 3000;
    private const int MaximumResults = 40;
    private static readonly string[] Extensions = [".sln", ".slnx", ".slnf"];
    private static readonly HashSet<string> SkippedFolders = new(["bin", "obj", "node_modules", "packages", "artifacts", "TestResults"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Solutions under the repository's top folder, or under the workspace's own folder outside a repository; nearest the top first, then
    /// by name. The workspace itself is one of them when it is a solution. A folder that cannot be read is left out.
    /// </summary>
    public static IReadOnlyList<string> Find(string workspacePath, CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        if (Path.GetDirectoryName(Path.GetFullPath(workspacePath)) is not { } folder) return found;
        var pending = new Queue<(string Folder, int Depth)>();
        pending.Enqueue((RepositoryFolder(folder) ?? folder, 0));
        for (int visited = 0; visited < MaximumFolders && found.Count < MaximumResults && pending.TryDequeue(out var next); visited++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                found.AddRange(Directory.EnumerateFiles(next.Folder, "*.sln*")
                    .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase));
                if (next.Depth == MaximumDepth) continue;
                foreach (var child in new DirectoryInfo(next.Folder).EnumerateDirectories().OrderBy(child => child.Name, StringComparer.OrdinalIgnoreCase))
                {
                    // A link can lead out of the repository or back into it.
                    if (child.Name.StartsWith('.') || SkippedFolders.Contains(child.Name) || child.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    pending.Enqueue((child.FullName, next.Depth + 1));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        return [.. found.Take(MaximumResults)];
    }

    /// <summary>The top of the repository or worktree <paramref name="folder"/> is in: the nearest folder with a <c>.git</c>.</summary>
    private static string? RepositoryFolder(string folder)
    {
        for (var current = folder; current is not null; current = Path.GetDirectoryName(current))
        {
            var dotGit = Path.Combine(current, ".git");
            if (Directory.Exists(dotGit) || File.Exists(dotGit)) return current;
        }
        return null;
    }
}
