namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// What a node of a project's tree is.
/// </summary>
internal enum ItemKind
{
    /// <summary>
    /// The project itself.
    /// </summary>
    Root,

    /// <summary>
    /// A folder.
    /// </summary>
    Folder,

    /// <summary>
    /// A file.
    /// </summary>
    File
}
