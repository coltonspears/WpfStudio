using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Where the text itself stands in a line. A row of references above a declaration makes its line taller, and what is drawn behind a
/// name there belongs to the name, not to that row as well.
/// </summary>
internal static class TextRows
{
    /// <summary>The places of a stretch of text, each as high as the text.</summary>
    public static IEnumerable<Rect> Of(TextView view, ISegment segment) =>
        BackgroundGeometryBuilder.GetRectsForSegment(view, segment).Select(place => WithoutRowAbove(view, place));

    /// <summary>The place of a whole line across the view, all its rows when it is wrapped.</summary>
    public static Rect OfLine(TextView view, VisualLine line)
    {
        double above = line.TextLines[0].Height - view.DefaultLineHeight;
        if (above <= 1) above = 0;
        return new Rect(0, line.VisualTop + above - view.VerticalOffset, view.ActualWidth, line.Height - above);
    }

    /// <summary>Adds selected text to a shape. Between its lines the shape stays closed, so only the first leaves out the row above it.</summary>
    public static void AddSelected(BackgroundGeometryBuilder shape, TextView view, ISegment segment, bool toLineEnds = false)
    {
        bool isFirst = true;
        foreach (var place in BackgroundGeometryBuilder.GetRectsForSegment(view, segment, toLineEnds))
        {
            // The first rectangle is that of the segment's first line only while that line is in view.
            bool begins = isFirst && view.GetVisualLine(view.Document.GetLineByOffset(segment.Offset).LineNumber) is not null;
            shape.AddRectangle(view, begins ? WithoutRowAbove(view, place) : place);
            isFirst = false;
        }
    }

    private static Rect WithoutRowAbove(TextView view, Rect place)
    {
        double above = place.Height - view.DefaultLineHeight;
        return above > 1 ? new Rect(place.X, place.Y + above, place.Width, view.DefaultLineHeight) : place;
    }
}
