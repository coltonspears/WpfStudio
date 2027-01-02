namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Makes what draws the signs of an editor.
/// </summary>
public interface IGlyphFactoryProvider
{
    /// <summary>
    /// Makes it.
    /// </summary>
    IGlyphFactory GetGlyphFactory(IWpfTextView view, IWpfTextViewMargin margin);
}
