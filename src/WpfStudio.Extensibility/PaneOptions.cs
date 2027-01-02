using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensibility;

/// <summary>
/// What a pane is called and where it opens.
/// </summary>
/// <param name="Title">Its title.</param>
public sealed record PaneOptions(string Title)
{
    /// <summary>
    /// Where it opens the first time. Afterwards it opens where the user has put it.
    /// </summary>
    public PaneSide Side { get; init; } = PaneSide.Bottom;

    /// <summary>
    /// The name of one of WpfStudio's icons for the command in the View menu that opens it, or empty.
    /// </summary>
    public string Icon { get; init; } = "";

    /// <summary>
    /// The shortcut that opens it, such as <c>Ctrl+Alt+T</c>, or empty. The user can change it.
    /// </summary>
    public string Shortcut { get; init; } = "";
}
