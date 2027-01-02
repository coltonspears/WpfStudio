using System.Windows;
using System.Windows.Media.TextFormatting;

namespace Microsoft.VisualStudio.Text.Formatting;

/// <summary>
/// The look of a line.
/// </summary>
/// <param name="defaultTextRunProperties">The look of its text.</param>
/// <param name="defaultTabSize">The width of a tab.</param>
public class TextFormattingParagraphProperties(TextFormattingRunProperties defaultTextRunProperties, double defaultTabSize) : TextParagraphProperties
{
    /// <summary>
    /// A line with tabs of the usual width.
    /// </summary>
    /// <param name="defaultTextRunProperties">The look of its text.</param>
    public TextFormattingParagraphProperties(TextFormattingRunProperties defaultTextRunProperties)
        : this(defaultTextRunProperties, 4 * defaultTextRunProperties.FontRenderingEmSize)
    {
    }

    /// <inheritdoc/>
    public override double DefaultIncrementalTab => defaultTabSize;

    /// <inheritdoc/>
    public override TextRunProperties DefaultTextRunProperties => defaultTextRunProperties;

    /// <inheritdoc/>
    public override bool FirstLineInParagraph => false;

    /// <inheritdoc/>
    public override FlowDirection FlowDirection => FlowDirection.LeftToRight;

    /// <inheritdoc/>
    public override double Indent => 0;

    /// <inheritdoc/>
    public override double LineHeight => 0;

    /// <inheritdoc/>
    public override TextAlignment TextAlignment => TextAlignment.Left;

    /// <inheritdoc/>
    public override TextMarkerProperties TextMarkerProperties => null;

    /// <inheritdoc/>
    public override TextWrapping TextWrapping => TextWrapping.Wrap;
}
