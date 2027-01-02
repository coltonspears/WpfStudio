namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Lets a part handle the mouse over the signs beside lines.
/// </summary>
public interface IGlyphMouseProcessorProvider
{
    /// <summary>
    /// Makes the handler, or returns null.
    /// </summary>
    IMouseProcessor GetAssociatedMouseProcessor(IWpfTextViewHost wpfTextViewHost, IWpfTextViewMargin margin);
}
