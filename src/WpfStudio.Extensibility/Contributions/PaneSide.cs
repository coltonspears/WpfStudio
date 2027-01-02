namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// Where a pane opens the first time.
/// </summary>
public enum PaneSide
{
    /// <summary>
    /// At the bottom, beside Output.
    /// </summary>
    Bottom,

    /// <summary>
    /// At the left, beside the Solution Explorer.
    /// </summary>
    Left,

    /// <summary>
    /// At the right.
    /// </summary>
    Right,

    /// <summary>
    /// As a tab among the documents.
    /// </summary>
    Document
}
