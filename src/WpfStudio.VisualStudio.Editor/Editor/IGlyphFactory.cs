using System.Windows;
using Microsoft.VisualStudio.Text.Formatting;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Draws the signs beside lines.
/// </summary>
public interface IGlyphFactory
{
    /// <summary>
    /// Makes the sign for a tag, or returns null.
    /// </summary>
    UIElement GenerateGlyph(IWpfTextViewLine line, IGlyphTag tag);
}
