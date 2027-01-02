namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Makes a margin for each editor.
/// </summary>
public interface IWpfTextViewMarginProvider
{
    /// <summary>
    /// Makes the margin, or returns null if the editor gets none.
    /// </summary>
    IWpfTextViewMargin CreateMargin(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin marginContainer);
}
