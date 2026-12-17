namespace WpfStudio.Core.Wpf.PreviewData;

/// <summary>
/// Where captured design data goes and how its view names it. A view's <c>d:DesignData</c> Source is read as the preview
/// reads it: beside the view, or from the project folder when it starts with a slash. A new file goes in a DesignData
/// folder beside the view, named after the view model's type; capturing again for a view that already reads a design data
/// file in the project writes that file.
/// </summary>
public static class LiveDataFileLocation
{
    public const string Folder = "DesignData";

    /// <summary>The file to write for this view: the one it already reads when that is in the project, else DesignData/&lt;type&gt;.xaml beside it.</summary>
    public static string DefaultPath(string viewPath, string projectDirectory, string? existingSource, string? rootType)
    {
        if (existingSource is not null && Resolve(viewPath, projectDirectory, existingSource) is { } existing) return existing;
        string name = string.IsNullOrEmpty(rootType) ? "PreviewData" : rootType[(rootType.LastIndexOf('.') + 1)..];
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(viewPath))!, Folder, name + ".xaml"));
    }

    /// <summary>The full path a view's Source names, or null when it is not a .xaml file inside the project.</summary>
    public static string? Resolve(string viewPath, string projectDirectory, string source)
    {
        string relative = source.Trim().Replace('\\', '/');
        int component = relative.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
        bool rooted = relative.StartsWith('/') || component >= 0;
        if (component >= 0) relative = relative[(component + ";component/".Length)..];
        relative = relative.TrimStart('/');
        if (relative.Length == 0 || relative.Contains(':', StringComparison.Ordinal) || !relative.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) return null;
        string start = rooted ? projectDirectory : Path.GetDirectoryName(Path.GetFullPath(viewPath))!;
        string path = Path.GetFullPath(Path.Combine(start, relative));
        return IsInside(path, projectDirectory) ? path : null;
    }

    /// <summary>
    /// The full path of a file the user named relative to the project folder, or why it cannot be used: it must be a .xaml
    /// file inside the project, and not the view itself.
    /// </summary>
    public static (string? Path, string? Error) FromProjectRelative(string projectDirectory, string viewPath, string text)
    {
        string relative = (text ?? "").Trim().Replace('\\', '/').TrimStart('/');
        if (relative.Length == 0) return (null, "Enter where to save the data, relative to the project folder.");
        if (!relative.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) return (null, "Design data is a .xaml file. End the name with .xaml.");
        if (relative.Split('/').Any(part => part is "" or "." or "..") || relative.IndexOfAny([':', '*', '?', '"', '<', '>', '|', '\'', '{', '}', ',']) >= 0)
            return (null, "Use a path inside the project folder, without .., quotes, braces or commas.");
        string path = Path.GetFullPath(Path.Combine(projectDirectory, relative));
        if (!IsInside(path, projectDirectory)) return (null, "Use a path inside the project folder.");
        if (string.Equals(path, Path.GetFullPath(viewPath), StringComparison.OrdinalIgnoreCase)) return (null, "That is the view itself. Choose another file name.");
        return (path, null);
    }

    /// <summary>The file's path relative to the project folder, with forward slashes, as the review shows it.</summary>
    public static string ProjectRelative(string projectDirectory, string path) => Path.GetRelativePath(projectDirectory, path).Replace('\\', '/');

    /// <summary>The Source the view declares the file with: relative to the view when the file is beside or below it, else from the project folder.</summary>
    public static string Source(string viewPath, string projectDirectory, string dataPath)
    {
        string viewDirectory = Path.GetDirectoryName(Path.GetFullPath(viewPath))!;
        return IsInside(dataPath, viewDirectory)
            ? Path.GetRelativePath(viewDirectory, dataPath).Replace('\\', '/')
            : "/" + ProjectRelative(projectDirectory, dataPath);
    }

    private static bool IsInside(string path, string directory)
    {
        string boundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(boundary, StringComparison.OrdinalIgnoreCase);
    }
}
