namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// Which files of the solution have a tool that makes another file from them. Every member is called on the UI thread.
/// </summary>
public interface IIdeCustomTools
{
    /// <summary>
    /// Reads what a project says about a file.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <param name="file">The file.</param>
    /// <returns>The tool.</returns>
    CustomTool Find(string project, string file);

    /// <summary>
    /// Gives a file a tool or takes it away.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <param name="file">The file.</param>
    /// <param name="tool">The tool's name, or null for none.</param>
    Task SetAsync(string project, string file, string? tool);

    /// <summary>
    /// Makes the file that a tool has written part of the project.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <param name="file">The source.</param>
    /// <param name="output">The file that was written.</param>
    Task AddOutputAsync(string project, string file, string output);
}
