namespace WpfStudio.Extensibility.Ide.Documents;

/// <summary>
/// What to do with changes that aren't saved.
/// </summary>
public enum UnsavedText
{
    /// <summary>
    /// Ask the user.
    /// </summary>
    Ask,

    /// <summary>
    /// Save them.
    /// </summary>
    Save,

    /// <summary>
    /// Drop them.
    /// </summary>
    Drop
}
