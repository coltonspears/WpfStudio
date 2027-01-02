namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The panes of extensions in the window. Members must be called on the UI thread.
/// </summary>
public interface IIdePanes
{
    /// <summary>
    /// Brings a pane to the front, and adds it to the window when it isn't there.
    /// </summary>
    /// <param name="id">The pane's id.</param>
    void Show(string id);

    /// <summary>
    /// Takes a pane out of the window.
    /// </summary>
    /// <param name="id">The pane's id.</param>
    void Close(string id);

    /// <summary>
    /// Changes the title of a pane.
    /// </summary>
    /// <param name="id">The pane's id.</param>
    /// <param name="title">The new title.</param>
    void SetTitle(string id, string title);

    /// <summary>
    /// Gives a pane a row of buttons above its content.
    /// </summary>
    /// <param name="id">The pane.</param>
    /// <param name="place">The place in the menus that the buttons have.</param>
    void SetToolbar(string id, string place);

    /// <summary>
    /// Whether a pane can be seen now.
    /// </summary>
    /// <param name="id">The pane's id.</param>
    /// <returns>True when it is in front.</returns>
    bool IsShown(string id);
}
