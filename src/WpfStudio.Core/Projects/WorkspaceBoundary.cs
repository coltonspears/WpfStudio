namespace WpfStudio.Core.Projects;

/// <summary>
/// The folders Solution Explorer may create, rename, move and delete in: the solution's folder and the folder of each of
/// its projects. Every path a file command is about to touch is checked here first, after it has been made absolute, so
/// that <c>..</c>, a rooted name or a link to another place cannot take the command outside the workspace.
/// </summary>
public sealed class WorkspaceBoundary
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly string[] _roots;
    private readonly Func<string, FileAttributes?> _attributes;

    /// <param name="roots">The solution folder and the project folders. Empty and missing entries are left out.</param>
    /// <param name="attributes">A folder's attributes, or null when it does not exist. The disk unless a test says otherwise.</param>
    public WorkspaceBoundary(IEnumerable<string?> roots, Func<string, FileAttributes?>? attributes = null)
    {
        _roots = roots.Where(root => !string.IsNullOrWhiteSpace(root)).Select(root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root!)))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(root => root.Length).ToArray();
        _attributes = attributes ?? DiskAttributes;
    }

    public IReadOnlyList<string> Roots => _roots;

    /// <summary>True when <paramref name="path"/> is one of the workspace's own folders, which no file command renames, moves or deletes.</summary>
    public bool IsRoot(string path) => _roots.Contains(Normalize(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Why no file command may rename, move or delete <paramref name="path"/>: it is one of the workspace's own folders, or one of
    /// those is in it. Null when it may. A solution, and the projects that refer to one, name a project by where it is.
    /// </summary>
    public string? FixedProblem(string path)
    {
        var name = Path.GetFileName(Normalize(path));
        if (IsRoot(path)) return $"{name} is a project or solution folder.";
        var inside = Normalize(path) + Path.DirectorySeparatorChar;
        return _roots.FirstOrDefault(root => root.StartsWith(inside, StringComparison.OrdinalIgnoreCase)) is { } held ? $"{name} holds the project folder {Path.GetFileName(held)}." : null;
    }

    public bool Contains(string path) => Problem(path) is null;

    /// <summary>Throws with the reason when <paramref name="path"/> may not be touched.</summary>
    public void Require(string path) { if (Problem(path) is { } problem) throw new InvalidOperationException(problem); }

    /// <summary>
    /// Why <paramref name="path"/> may not be touched, or null when it may: it must lie in a workspace folder, outside
    /// <c>bin</c>, <c>obj</c>, <c>.git</c> and <c>.vs</c>, and no folder on the way to it may be a link or junction.
    /// </summary>
    public string? Problem(string path)
    {
        string full;
        try { full = Normalize(path); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return "That is not a valid path."; }
        var name = Path.GetFileName(full);
        // The innermost folder that holds the path decides: a project inside the solution folder is judged from its own folder.
        if (_roots.FirstOrDefault(candidate => full.Equals(candidate, PathComparison) || full.StartsWith(candidate + Path.DirectorySeparatorChar, PathComparison)) is not { } root)
            return $"{name} is outside the solution's folders. Solution Explorer only changes files inside them.";
        var current = root;
        foreach (var segment in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (ItemNames.IsProtectedFolder(segment)) return $"{name} is in the {segment} folder, which is kept for build output and tools.";
            current = Path.Combine(current, segment);
            if (_attributes(current) is { } attributes && attributes.HasFlag(FileAttributes.Directory) && attributes.HasFlag(FileAttributes.ReparsePoint))
                return $"{Path.GetFileName(current)} is a link to another folder. Solution Explorer does not change files through links.";
        }
        return null;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static FileAttributes? DiskAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
}
