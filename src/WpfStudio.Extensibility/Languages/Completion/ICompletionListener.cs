namespace WpfStudio.Extensibility.Languages.Completion;

/// <summary>
/// Follows a list of entries on the screen.
/// </summary>
public interface ICompletionListener
{
    /// <summary>
    /// The list shows the entries.
    /// </summary>
    /// <param name="list">The list.</param>
    void OnShown(IShownCompletion list);

    /// <summary>
    /// The list is gone, or never showed.
    /// </summary>
    void OnGone();
}
