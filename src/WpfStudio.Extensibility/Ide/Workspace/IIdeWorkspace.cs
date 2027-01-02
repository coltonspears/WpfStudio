namespace WpfStudio.Extensibility.Ide.Workspace;

/// <summary>
/// The open solution. Every member is called on the UI thread.
/// </summary>
public interface IIdeWorkspace
{
    /// <summary>
    /// The open solution, or null.
    /// </summary>
    IdeSolution? Solution { get; }

    /// <summary>
    /// The configuration that builds use, such as Debug.
    /// </summary>
    string Configuration { get; }

    /// <summary>
    /// The configurations of the solution.
    /// </summary>
    IReadOnlyList<string> Configurations { get; }

    /// <summary>
    /// The project that starts. Null when none is chosen.
    /// </summary>
    string? StartupProject { get; }

    /// <summary>
    /// What is selected in the Solution Explorer.
    /// </summary>
    string? SelectedPath { get; }

    /// <summary>
    /// Opens a solution or project in place of the open one.
    /// </summary>
    /// <param name="path">The file.</param>
    Task OpenAsync(string path);

    /// <summary>
    /// Closes the open solution.
    /// </summary>
    Task CloseAsync();

    /// <summary>
    /// Chooses the project that starts.
    /// </summary>
    /// <param name="project">The project file.</param>
    void Start(string project);

    /// <summary>
    /// Chooses the configuration that builds use.
    /// </summary>
    /// <param name="configuration">One of <see cref="Configurations"/>.</param>
    void Configure(string configuration);

    /// <summary>
    /// Makes files part of a project, which are on disk already.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <param name="files">The files.</param>
    /// <returns>False when the user has declined the change of the project file.</returns>
    Task<bool> AddFilesAsync(string project, IReadOnlyList<string> files);

    /// <summary>
    /// Adds projects to the solution, which are on disk already.
    /// </summary>
    /// <param name="projects">The project files.</param>
    Task AddProjectsAsync(IReadOnlyList<string> projects);

    /// <summary>
    /// Takes files out of a project. They stay on disk.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <param name="files">The files.</param>
    Task RemoveFilesAsync(string project, IReadOnlyList<string> files);

    /// <summary>
    /// Reads the projects again, because their files have changed on disk.
    /// </summary>
    void Refresh();
}
