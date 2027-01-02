namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Hears of every new editor.
/// </summary>
public interface IWpfTextViewCreationListener
{
    /// <summary>
    /// An editor has been made.
    /// </summary>
    void TextViewCreated(IWpfTextView textView);
}
