using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Underlines what extensions mark as wrong.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="parts">Has the tags and the looks.</param>
internal sealed class ErrorRenderer(EditorView view, ViewParts parts) : TagRenderer<IErrorTag>(view, parts)
{
    private const double Step = 2;

    /// <inheritdoc/>
    public override KnownLayer Layer => KnownLayer.Selection;

    /// <inheritdoc/>
    protected override void Draw(TextView textView, DrawingContext drawing, IErrorTag tag, SnapshotSpan span)
    {
        var format = Formats.GetProperties(tag.ErrorType);
        var brush = (format[EditorFormatDefinition.ForegroundBrushId] ?? format[EditorFormatDefinition.BackgroundBrushId]) as Brush;
        if (brush is null)
        {
            return;
        }

        var pen = new Pen(brush, 1);
        pen.Freeze();
        var segment = new TextSegment { StartOffset = span.Start, Length = Math.Max(1, span.Length) };
        foreach (var box in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            drawing.DrawGeometry(null, pen, Squiggle(box.BottomLeft, Math.Max(box.Width, 3 * Step)));
        }
    }

    private static StreamGeometry Squiggle(Point start, double width)
    {
        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(start, isFilled: false, isClosed: false);
            for (var step = 1; step * Step <= width; step++)
            {
                context.LineTo(new Point(start.X + (step * Step), start.Y - (step % 2 == 0 ? 0 : Step)), isStroked: true, isSmoothJoin: true);
            }
        }

        line.Freeze();

        return line;
    }
}
