namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// The dialogs of the window.
/// </summary>
public interface IIdeDialogs
{
    /// <summary>
    /// The window that dialogs of extensions belong to.
    /// </summary>
    object? OwnerWindow { get; }

    /// <summary>
    /// Shows a question or message and waits for the answer. It must be called on the UI thread.
    /// </summary>
    /// <param name="question">What to show.</param>
    /// <returns>The number of the chosen button, or -1 when the dialog was closed.</returns>
    int Ask(IdeQuestion question);

    /// <summary>
    /// Asks the user for a text.
    /// </summary>
    /// <param name="question">The question. Its first button takes the text.</param>
    /// <param name="text">The text at the start.</param>
    /// <returns>The text. Null when the user chose another button.</returns>
    string? AskText(IdeQuestion question, string text);
}
