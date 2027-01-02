namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// What happens to something that is dragged over an entry.
/// </summary>
public enum EntryDragStep
{
    /// <summary>
    /// It comes over the entry.
    /// </summary>
    Enter,

    /// <summary>
    /// It is still over the entry.
    /// </summary>
    Over,

    /// <summary>
    /// It leaves the entry.
    /// </summary>
    Leave,

    /// <summary>
    /// It is dropped on the entry.
    /// </summary>
    Drop
}
