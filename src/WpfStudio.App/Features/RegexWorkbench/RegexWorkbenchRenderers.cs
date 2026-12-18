using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Features.RegexWorkbench;

/// <summary>
/// Paints the matches behind the sample text: two alternating colours so neighbouring matches stay apart, and the selected
/// match stronger, with an outline. Only matches on the lines in view are drawn. Colours come from the theme when drawn.
/// </summary>
internal sealed class RegexWorkbenchMatchRenderer(TextEditor editor) : IBackgroundRenderer
{
    private IReadOnlyList<RegexWorkbenchHighlight> _highlights = [];
    public KnownLayer Layer => KnownLayer.Selection;

    public void Show(IReadOnlyList<RegexWorkbenchHighlight> highlights)
    {
        _highlights = highlights;
        editor.TextArea.TextView.InvalidateLayer(Layer);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!textView.VisualLinesValid || textView.VisualLines.Count == 0 || _highlights.Count == 0) return;
        var first = textView.VisualLines[0].FirstDocumentLine.Offset;
        var last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        var length = editor.Document.TextLength;
        var even = Brush("FindMatchBrush", Color.FromArgb(0x66, 0xE3, 0xB4, 0x58));
        var odd = Brush("AccentSoftBrush", Color.FromArgb(0x66, 0x8C, 0x94, 0xFF));
        var selected = Brush("EditorSelectionBrush", Color.FromArgb(0x99, 0x5B, 0x63, 0xE6));
        var outline = new Pen(Brush("AccentBrush", Color.FromRgb(0x8C, 0x94, 0xFF)), 1.5);
        outline.Freeze();
        foreach (var highlight in _highlights)
        {
            if (highlight.Start > last || highlight.Start + highlight.Length < first || highlight.Start > length) continue;
            var segment = new TextSegment { StartOffset = highlight.Start, Length = Math.Min(Math.Max(highlight.Length, 0), length - highlight.Start) };
            if (segment.Length == 0)
            {
                // An empty match is shown as a thin bar where it is.
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = segment.StartOffset, Length = 0 }))
                    drawingContext.DrawRectangle(highlight.Selected ? outline.Brush : even, null, new Rect(rect.Left - 1, rect.Top, 2, rect.Height));
                continue;
            }
            var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 2 };
            builder.AddSegment(textView, segment);
            if (builder.CreateGeometry() is not { } geometry) continue;
            drawingContext.DrawGeometry(highlight.Selected ? selected : highlight.Alternate ? odd : even, highlight.Selected ? outline : null, geometry);
        }
    }

    private Brush Brush(string key, Color fallback) => editor.TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
}

/// <summary>Underlines the character of the pattern where the engine says it goes wrong, or marks the end when it runs out.</summary>
internal sealed class RegexWorkbenchErrorRenderer(TextEditor editor) : IBackgroundRenderer
{
    private int _offset = -1;
    public KnownLayer Layer => KnownLayer.Selection;

    public void Show(int offset)
    {
        _offset = offset;
        editor.TextArea.TextView.InvalidateLayer(Layer);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var length = editor.Document.TextLength;
        if (_offset < 0 || !textView.VisualLinesValid) return;
        var pen = new Pen(editor.TryFindResource("DangerBrush") as Brush ?? Brushes.IndianRed, 2);
        pen.Freeze();
        // The engine's offset is where it stopped reading: the character before it, or the end of the pattern.
        var start = Math.Clamp(_offset - 1, 0, Math.Max(0, length - 1));
        var segment = new TextSegment { StartOffset = start, Length = length == 0 ? 0 : 1 };
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            var width = Math.Max(rect.Width, 6);
            drawingContext.DrawLine(pen, new Point(rect.Left, rect.Bottom - 1), new Point(rect.Left + width, rect.Bottom - 1));
        }
    }
}
