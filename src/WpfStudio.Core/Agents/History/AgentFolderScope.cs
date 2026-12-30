namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The folders whose conversations belong to the open solution: everything in its Git repository, because an agent is as
/// often started in the repository's root as beside the solution file. Without a repository it is the solution's folder.
/// </summary>
public sealed class AgentFolderScope
{
    private AgentFolderScope(string folder, string root)
    {
        Folder = folder;
        Root = root;
    }

    /// <summary>
    /// The solution's folder.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// The folder that holds every folder in scope.
    /// </summary>
    public string Root { get; }

    /// <summary>
    /// The scope of a solution in <paramref name="folder"/>.
    /// </summary>
    public static AgentFolderScope Around(string folder)
    {
        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Some people keep their profile itself in Git, and every project on the computer would be in that scope.
        for (var root = start; root is not null && !IsSame(root, home); root = Path.GetDirectoryName(root))
        {
            // A linked worktree has a file of this name instead of a folder.
            if (Path.Exists(Path.Combine(root, ".git")))
            {
                return new AgentFolderScope(start, root);
            }
        }

        return new AgentFolderScope(start, start);
    }

    /// <summary>
    /// The scope that holds only <paramref name="folder"/> and what is below it.
    /// </summary>
    public static AgentFolderScope Below(string folder)
    {
        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        return new AgentFolderScope(start, start);
    }

    /// <summary>
    /// Whether two paths name the same folder.
    /// </summary>
    public static bool IsSame(string? first, string? second) =>
        first is not null
        && second is not null
        && string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether conversations held in <paramref name="folder"/> are in scope.
    /// </summary>
    public bool Includes(string? folder) =>
        folder is not null
        && (IsSame(folder, Root) || folder.StartsWith(Path.TrimEndingDirectorySeparator(Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
}
