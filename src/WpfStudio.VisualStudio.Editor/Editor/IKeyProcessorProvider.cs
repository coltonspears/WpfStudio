namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Lets a part handle the keys of an editor.
/// </summary>
public interface IKeyProcessorProvider
{
    /// <summary>
    /// Makes the handler, or returns null.
    /// </summary>
    KeyProcessor GetAssociatedProcessor(IWpfTextView wpfTextView);
}
