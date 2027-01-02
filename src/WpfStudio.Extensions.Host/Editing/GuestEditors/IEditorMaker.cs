using ICSharpCode.AvalonEdit;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// What the window lends to the editors that extensions make, so that they look like its own.
/// </summary>
public interface IEditorMaker
{
    /// <summary>
    /// Makes an editor without a text.
    /// </summary>
    TextEditor Create();

    /// <summary>
    /// Opens a list at the caret. It closes by itself, and tells the offer's listener.
    /// </summary>
    /// <param name="editor">The editor.</param>
    /// <param name="offer">The entries.</param>
    /// <param name="accept">Puts an entry into the text. With it comes what the user typed to take it, or null for Tab, Enter and a click.</param>
    void ShowList(TextEditor editor, CompletionOffer offer, Action<ICompletionItem, string?> accept);
}
