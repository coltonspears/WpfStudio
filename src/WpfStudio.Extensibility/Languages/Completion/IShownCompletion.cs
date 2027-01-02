namespace WpfStudio.Extensibility.Languages.Completion;

/// <summary>
/// A list of entries on the screen. Every member is called on the UI thread.
/// </summary>
public interface IShownCompletion
{
    /// <summary>
    /// The selected entry. Null when it is one of WpfStudio's own, or none.
    /// </summary>
    ICompletionItem? Selected { get; }

    /// <summary>
    /// Takes the selected entry.
    /// </summary>
    void Accept();

    /// <summary>
    /// Takes the list away.
    /// </summary>
    void Close();
}
