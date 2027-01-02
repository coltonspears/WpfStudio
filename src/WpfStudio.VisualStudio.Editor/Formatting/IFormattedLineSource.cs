using System.Collections.ObjectModel;
using System.Windows.Media.TextFormatting;

namespace Microsoft.VisualStudio.Text.Formatting;

/// <summary>
/// Formats lines and tells how big they are.
/// </summary>
public interface IFormattedLineSource
{
    /// <summary>
    /// The text that lines are made from.
    /// </summary>
    ITextSnapshot SourceTextSnapshot { get; }

    /// <summary>
    /// The text with what is hidden in the view left out.
    /// </summary>
    ITextSnapshot TopTextSnapshot { get; }

    /// <summary>
    /// Puts text and drawings in order.
    /// </summary>
    ITextAndAdornmentSequencer TextAndAdornmentSequencer { get; }

    /// <summary>
    /// The number of spaces in a tab.
    /// </summary>
    int TabSize { get; }

    /// <summary>
    /// The space before every line.
    /// </summary>
    double BaseIndentation { get; }

    /// <summary>
    /// Where lines are wrapped, or 0.
    /// </summary>
    double WordWrapWidth { get; }

    /// <summary>
    /// The furthest that the rest of a wrapped line is indented.
    /// </summary>
    double MaxAutoIndent { get; }

    /// <summary>
    /// The width of a column.
    /// </summary>
    double ColumnWidth { get; }

    /// <summary>
    /// The height of a line.
    /// </summary>
    double LineHeight { get; }

    /// <summary>
    /// The height of text above its baseline.
    /// </summary>
    double TextHeightAboveBaseline { get; }

    /// <summary>
    /// The height of text below its baseline.
    /// </summary>
    double TextHeightBelowBaseline { get; }

    /// <summary>
    /// The look of text that nothing else describes.
    /// </summary>
    TextRunProperties DefaultTextProperties { get; }

    /// <summary>
    /// Text is formatted for a display.
    /// </summary>
    bool UseDisplayMode { get; }

    /// <summary>
    /// Formats a line of text.
    /// </summary>
    Collection<IFormattedLine> FormatLineInVisualBuffer(ITextSnapshotLine visualLine);
}
