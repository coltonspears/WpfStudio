using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using TextView = ICSharpCode.AvalonEdit.Rendering.TextView;

namespace WpfStudio.Extensions.Host.Editing.Views;

/// <summary>
/// The measures of a view's lines.
/// </summary>
/// <param name="view">The editor.</param>
internal sealed class LineSource(EditorView view) : IFormattedLineSource, ILineTransformSource
{
    private static readonly LineTransform s_plain = new(0, 0, 1);

    /// <inheritdoc/>
    public ITextSnapshot SourceTextSnapshot => view.TextSnapshot;

    /// <inheritdoc/>
    public ITextSnapshot TopTextSnapshot => view.TextSnapshot;

    /// <inheritdoc/>
    public ITextAndAdornmentSequencer TextAndAdornmentSequencer => throw Unavailable();

    /// <inheritdoc/>
    public int TabSize => view.Editor.Options.IndentationSize;

    /// <inheritdoc/>
    public double BaseIndentation => 0;

    /// <inheritdoc/>
    public double WordWrapWidth => view.Editor.WordWrap ? view.ViewportWidth : 0;

    /// <inheritdoc/>
    public double MaxAutoIndent => 0;

    /// <inheritdoc/>
    public double ColumnWidth => TextView.WideSpaceWidth;

    /// <inheritdoc/>
    public double LineHeight => TextView.DefaultLineHeight;

    /// <inheritdoc/>
    public double TextHeightAboveBaseline => TextView.DefaultBaseline;

    /// <inheritdoc/>
    public double TextHeightBelowBaseline => LineHeight - TextHeightAboveBaseline;

    /// <inheritdoc/>
    public TextRunProperties DefaultTextProperties
    {
        get
        {
            var area = view.Area;

            return TextFormattingRunProperties.CreateTextFormattingRunProperties(
                new Typeface(area.FontFamily, area.FontStyle, area.FontWeight, area.FontStretch),
                area.FontSize,
                (area.Foreground as SolidColorBrush)?.Color ?? Colors.Gray);
        }
    }

    /// <inheritdoc/>
    public bool UseDisplayMode => TextOptions.GetTextFormattingMode(view.Area) == TextFormattingMode.Display;

    private TextView TextView => view.Area.TextView;

    /// <inheritdoc/>
    public Collection<IFormattedLine> FormatLineInVisualBuffer(ITextSnapshotLine visualLine) => throw Unavailable();

    /// <inheritdoc/>
    public LineTransform GetLineTransform(ITextViewLine line, double yPosition, ViewRelativePosition placement) => s_plain;

    private static NotSupportedException Unavailable() => new("WpfStudio's editor lays out its lines itself.");
}
