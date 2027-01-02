namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// What a row of Solution Explorer stands for.
/// </summary>
public enum ExplorerItemKind
{
    /// <summary>
    /// The solution itself, above all projects.
    /// </summary>
    Solution,

    /// <summary>
    /// A project that is loaded.
    /// </summary>
    Project,

    /// <summary>
    /// A folder of a project.
    /// </summary>
    Folder,

    /// <summary>
    /// A file of a project.
    /// </summary>
    File
}
