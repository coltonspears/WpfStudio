namespace WpfStudio.Extensibility.Languages;

/// <summary>
/// A place in the text of an open file that the editor asks about.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Offset">The place in its text.</param>
public sealed record CodePlace(string Path, int Offset)
{
    /// <summary>
    /// Where the selection begins. The place itself when nothing is selected.
    /// </summary>
    public int SelectionStart { get; init; } = Offset;

    /// <summary>
    /// How much is selected.
    /// </summary>
    public int SelectionLength { get; init; }
}
