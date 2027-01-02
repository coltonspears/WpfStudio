namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// How the user opens an entry.
/// </summary>
public enum EntryOpening
{
    /// <summary>
    /// With a single click, to have a look. Happens only to entries with <see cref="ExplorerEntry.CanOpenOnClick"/>.
    /// </summary>
    Click,

    /// <summary>
    /// With a double click.
    /// </summary>
    DoubleClick,

    /// <summary>
    /// With the Enter key.
    /// </summary>
    Key
}
