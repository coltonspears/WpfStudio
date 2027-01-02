namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// The open solution, as it was at one moment.
/// </summary>
/// <param name="Path">The solution file, or the project file when a project was opened by itself.</param>
/// <param name="Projects">The loaded projects.</param>
public sealed record IdeSolution(string Path, IReadOnlyList<IdeProject> Projects)
{
    /// <summary>
    /// The folder with the solution file.
    /// </summary>
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";

    /// <summary>
    /// The solution's name.
    /// </summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>
    /// The project that a file belongs to. Null when it is in none.
    /// </summary>
    /// <param name="file">The file's path.</param>
    public IdeProject? ProjectOf(string file) =>
        Projects.FirstOrDefault(project => project.Path.Equals(file, StringComparison.OrdinalIgnoreCase) || project.Files.Any(item => item.Path.Equals(file, StringComparison.OrdinalIgnoreCase)));
}
