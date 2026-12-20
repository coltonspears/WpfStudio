namespace WpfStudio.Core.Projects;

/// <summary>
/// Which of a project's items Solution Explorer may change on disk. A project can list files from outside its own folder
/// (a linked item, <c>&lt;Compile Include="..\Shared\Version.cs" Link="Version.cs" /&gt;</c>), usually shared with other
/// projects. Such a file, and the folders the tree shows on the way to it, are never deleted, renamed or moved from that
/// project's tree: the item can only be removed from the project, which leaves the file alone.
/// </summary>
public static class ProjectScope
{
    /// <summary>True when <paramref name="path"/> lies inside the folder of <paramref name="projectPath"/>, after <c>..</c> is resolved. The folder itself is not inside.</summary>
    public static bool Contains(string projectPath, string path)
    {
        var folder = Folder(projectPath);
        var full = Full(path);
        return full is not null && folder is not null && FileMoves.IsUnder(full, folder);
    }

    /// <summary>True when <paramref name="directory"/> is the project's folder or a folder inside it: new items, pastes and drops may go there.</summary>
    public static bool HoldsFolder(string projectPath, string directory)
    {
        var folder = Folder(projectPath);
        var full = Full(directory);
        return full is not null && folder is not null && (full.Equals(folder, StringComparison.OrdinalIgnoreCase) || FileMoves.IsUnder(full, folder));
    }

    /// <summary>
    /// Why an item of <paramref name="projectPath"/> at <paramref name="path"/> may not be deleted, renamed or moved, or null
    /// when it may: it must lie inside the project's own folder.
    /// </summary>
    public static string? ItemProblem(string projectPath, string path, string action) => Contains(projectPath, path) ? null
        : $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(path))} is outside the folder of {Path.GetFileNameWithoutExtension(projectPath)}: it is linked into the project, and other projects may use it. It can only be removed from the project, not {action}.";

    /// <summary>Why the project's items may not be put in <paramref name="directory"/>, or null when they may.</summary>
    public static string? FolderProblem(string projectPath, string directory) => HoldsFolder(projectPath, directory) ? null
        : $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))} is outside the folder of {Path.GetFileNameWithoutExtension(projectPath)}. New items, pastes and drops go inside a project's own folder.";

    private static string? Folder(string projectPath) => Path.GetDirectoryName(Full(projectPath)) is { Length: > 0 } folder ? Path.TrimEndingDirectorySeparator(folder) : null;

    private static string? Full(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
