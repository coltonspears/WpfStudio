namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Lets a part handle the mouse over an editor.
/// </summary>
public interface IMouseProcessorProvider
{
    /// <summary>
    /// Makes the handler, or returns null.
    /// </summary>
    IMouseProcessor GetAssociatedProcessor(IWpfTextView wpfTextView);
}
