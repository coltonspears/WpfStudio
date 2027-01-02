namespace WpfStudio.Extensibility.Ide.Documents;

/// <summary>
/// What happened to a document.
/// </summary>
public enum DocumentChange
{
    /// <summary>
    /// It was opened.
    /// </summary>
    Opened,

    /// <summary>
    /// Its text changed.
    /// </summary>
    Edited,

    /// <summary>
    /// It is about to be written to disk.
    /// </summary>
    Saving,

    /// <summary>
    /// It was written to disk.
    /// </summary>
    Saved,

    /// <summary>
    /// It became the active one.
    /// </summary>
    Activated,

    /// <summary>
    /// Its <c>.editorconfig</c> files say something else about it.
    /// </summary>
    Configured,

    /// <summary>
    /// It was closed.
    /// </summary>
    Closed
}
