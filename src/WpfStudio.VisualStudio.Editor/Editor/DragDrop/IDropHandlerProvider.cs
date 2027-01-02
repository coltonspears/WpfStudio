namespace Microsoft.VisualStudio.Text.Editor.DragDrop;

/// <summary>
/// Makes the handler for what is dropped on an editor.
/// </summary>
public interface IDropHandlerProvider
{
    /// <summary>
    /// Makes the handler, or returns null.
    /// </summary>
    IDropHandler GetAssociatedDropHandler(IWpfTextView wpfTextView);
}
