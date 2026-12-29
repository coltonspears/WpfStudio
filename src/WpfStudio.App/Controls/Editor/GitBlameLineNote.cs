using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Draws the caret line's blame note after the line's last character. It is painted beside the text, not part of it, so it
/// never moves text, is never selected or copied, takes no part in word wrap and the caret cannot reach it.
/// </summary>
internal sealed class GitBlameLineNote(EditorSurface owner, GitBlameLineView view) : IBackgroundRenderer
{
    private FormattedText? _text;
    private (string Text, double Size, FontFamily Font, Color Color, double Dpi)? _textKey;

    public KnownLayer Layer => KnownLayer.Background;
    /// <summary>Where the note was last drawn, in text view coordinates; empty when none is shown.</summary>
    public Rect Bounds { get; private set; } = Rect.Empty;
    public bool Contains(Point point) => !Bounds.IsEmpty && Bounds.Contains(point);

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        Bounds = Rect.Empty;
        if (view.ShownNote is not { } note || !textView.VisualLinesValid || note.Line > textView.Document.LineCount) return;
        // Only a line that is on screen has a visual line; the note is not drawn for any other.
        if (textView.GetVisualLine(note.Line) is not { } line) return;
        var end = line.GetVisualPosition(line.VisualLength, VisualYPosition.TextTop) - textView.ScrollOffset;
        var text = Format(textView, note.Text);
        var x = end.X + textView.WideSpaceWidth * 2 + owner.DebugInlineWidth(note.Line) + owner.Problems.WidthAt(note.Line); // Two spaces of padding after the text, and after what else stands there.
        var y = end.Y + Math.Max(0, (textView.DefaultLineHeight - text.Height) / 2);
        drawingContext.DrawText(text, new Point(x, y));
        Bounds = new Rect(x, y, text.Width, text.Height);
    }

    // Made again only when the note, the font or the theme changes; redraws reuse it.
    private FormattedText Format(TextView textView, string note)
    {
        var brush = owner.TryFindResource("InlayHintBrush") as SolidColorBrush ?? Brushes.Gray;
        var dpi = VisualTreeHelper.GetDpi(textView).PixelsPerDip;
        var key = (note, owner.FontSize, owner.FontFamily, brush.Color, dpi);
        if (_text is not null && Equals(_textKey, key)) return _text;
        var frozen = (Brush)brush.GetCurrentValueAsFrozen();
        _text = new FormattedText(note, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(owner.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), owner.FontSize, frozen, dpi);
        _textKey = key;
        return _text;
    }
}
